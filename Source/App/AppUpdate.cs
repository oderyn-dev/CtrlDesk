using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;

namespace CtrlDesk
{
    // Finds newer builds without a release server: Build.ps1 stamps the git clone, branch and commit it built from,
    // so the app can ask that same clone whether the branch has moved on, then let Update.ps1 pull, build and reinstall.
    internal static class AppUpdate
    {
        internal const string ReleasePage = "https://github.com/oderyn-dev/CtrlDesk/releases/latest";
        internal static bool ReleaseBuild { get { return Stamp("CtrlDesk.Channel") == "Release"; } }
        // A folder picked in settings wins over the one stamped at build time.
        internal static string Repository
        {
            get
            {
                string chosen = null;
                try { chosen = Installation.Setting("UpdateRepository"); } catch (Exception) { }
                return String.IsNullOrEmpty(chosen) ? Stamp("CtrlDesk.Repository") : chosen;
            }
        }
        internal static string Branch
        {
            get
            {
                var stamped = Stamp("CtrlDesk.Branch");
                if (!String.IsNullOrEmpty(stamped) && Repository == Stamp("CtrlDesk.Repository")) return stamped;
                var repository = Repository;
                var current = String.IsNullOrEmpty(repository) ? null : Git(repository, "rev-parse --abbrev-ref HEAD", 10000);
                return String.IsNullOrEmpty(current) || current == "HEAD" ? stamped : current;
            }
        }
        internal static string Commit { get { return Stamp("CtrlDesk.Commit"); } }

        internal static void ChooseRepository(string folder)
        {
            if (!Directory.Exists(Path.Combine(folder, ".git"))) throw new InvalidOperationException("git으로 받은 CtrlDesk 소스 폴더가 아니에요. (.git 폴더가 없어요)");
            if (!File.Exists(Path.Combine(folder, "Update.ps1"))) throw new InvalidOperationException("이 폴더에 Update.ps1이 없어요. 먼저 git pull로 최신 코드를 받으세요.");
            Installation.SetSetting("UpdateRepository", folder);
        }

        // Why update checks cannot run, or null when they can.
        internal static string Problem
        {
            get
            {
                var repository = Repository;
                if (String.IsNullOrEmpty(repository)) return "이 실행 파일에는 소스 폴더 정보가 없어요. 아래에서 소스 폴더를 지정하세요.";
                if (!Directory.Exists(Path.Combine(repository, ".git"))) return "소스 폴더를 찾을 수 없어요: " + repository;
                if (!File.Exists(Path.Combine(repository, "Update.ps1"))) return "소스 폴더에 Update.ps1이 없어요. 지금 업데이트를 누르면 최신 코드를 받아 설치합니다.";
                if (String.IsNullOrEmpty(Branch)) return "소스 폴더의 브랜치를 알 수 없어요.";
                return null;
            }
        }

        // "1.4.0 · f97656d" when the build was stamped, otherwise just the version.
        internal static string Label
        {
            get
            {
                var commit = Commit;
                return Installation.Version + (String.IsNullOrEmpty(commit) ? "" : " · " + commit.Substring(0, Math.Min(7, commit.Length)));
            }
        }

        internal static bool Available
        {
            get
            {
                if (ReleaseBuild) return false;
                var repository = Repository;
                return !String.IsNullOrEmpty(repository) && !String.IsNullOrEmpty(Branch) &&
                    Directory.Exists(Path.Combine(repository, ".git")) && File.Exists(Path.Combine(repository, "Update.ps1"));
            }
        }

        private static string Stamp(string key)
        {
            var found = typeof(AppUpdate).Assembly.GetCustomAttributes(typeof(AssemblyMetadataAttribute), false)
                .Cast<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key);
            return found == null ? null : found.Value;
        }

        // The commit the branch now points to on GitHub, or null when it matches this build or cannot be checked.
        internal static Task<string> NewerCommit()
        {
            if (!Available) return Task.FromResult<string>(null);
            var repository = Repository;
            var branch = Branch;
            var commit = Commit;
            return Task.Run(delegate
            {
                if (Git(repository, "fetch --quiet origin " + Quote(branch), 90000) == null) return null;
                var remote = Git(repository, "rev-parse FETCH_HEAD", 15000);
                if (String.IsNullOrEmpty(remote)) return null;
                // An older build without a stamp cannot tell; offer the update so it can catch up once.
                if (String.IsNullOrEmpty(commit)) return remote;
                if (remote.StartsWith(commit, StringComparison.OrdinalIgnoreCase)) return null;
                // Only offer commits that come after this build, never an older or unrelated one.
                return Git(repository, "merge-base --is-ancestor " + commit + " " + remote, 15000) == null ? null : remote;
            });
        }

        // Runs Update.ps1 in its own window so the person can see the build; it ends by reinstalling and restarting CtrlDesk.
        internal static void Start()
        {
            var repository = Repository;
            if (String.IsNullOrEmpty(repository) || !Directory.Exists(Path.Combine(repository, ".git")))
                throw new InvalidOperationException("업데이트할 소스 폴더를 먼저 지정하세요. (설정 → 프로그램 → 소스 폴더 선택)");
            var branch = Branch;
            // Pull first in case this clone predates Update.ps1, then hand over to the script.
            var command = "Set-Location -LiteralPath '" + repository.Replace("'", "''") + "'; " +
                (String.IsNullOrEmpty(branch) ? "git pull --ff-only; " : "git pull --ff-only origin '" + branch.Replace("'", "''") + "'; ") +
                "if (Test-Path .\\Update.ps1) { & .\\Update.ps1" + (String.IsNullOrEmpty(branch) ? "" : " -Branch '" + branch.Replace("'", "''") + "'") +
                " } else { Write-Host 'Update.ps1이 없어요.'; Read-Host 'Enter' }";
            Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -Command \"" + command + "\"")
            { UseShellExecute = true, WorkingDirectory = repository });
        }

        private static string Quote(string value) { return "\"" + value.Replace("\"", "") + "\""; }

        // Output of a git command, or null when git is missing, fails or runs too long.
        private static string Git(string repository, string arguments, int timeout)
        {
            try
            {
                var info = new ProcessStartInfo("git", "-C " + Quote(repository) + " " + arguments)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var process = Process.Start(info))
                {
                    var output = process.StandardOutput.ReadToEndAsync();
                    process.StandardError.ReadToEndAsync();
                    if (!process.WaitForExit(timeout)) { try { process.Kill(); } catch (InvalidOperationException) { } return null; }
                    return process.ExitCode == 0 ? output.Result.Trim() : null;
                }
            }
            catch (System.ComponentModel.Win32Exception) { return null; }
            catch (InvalidOperationException) { return null; }
        }
    }
}
