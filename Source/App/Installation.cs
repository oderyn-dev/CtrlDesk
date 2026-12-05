using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace CtrlDesk
{
    // The portable executable and Setup use the same per-user location, shortcuts and Apps entry.
    internal static class Installation
    {
        internal const string Name = "CtrlDesk";
        internal const string ExitName = @"Local\WorkCalendar.Exit";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CtrlDesk";
        private const string SettingsKey = @"Software\CtrlDesk";

        internal static string Directory
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name); }
        }

        internal static string InstalledExe { get { return Path.Combine(Directory, Name + ".exe"); } }

        internal static string CurrentExe
        {
            get
            {
                var entry = Assembly.GetEntryAssembly();
                return Path.GetFullPath(entry != null ? entry.Location : Process.GetCurrentProcess().MainModule.FileName);
            }
        }

        internal static bool IsInstalled { get { return File.Exists(InstalledExe); } }

        internal static bool RunningInstalled
        {
            get { return String.Equals(CurrentExe, Path.GetFullPath(InstalledExe), StringComparison.OrdinalIgnoreCase); }
        }

        internal static string Version
        {
            get { var v = typeof(Installation).Assembly.GetName().Version; return v.Major + "." + v.Minor + "." + v.Build; }
        }

        private static string LaunchTarget { get { return IsInstalled ? InstalledExe : CurrentExe; } }

        internal static bool StartsWithWindows
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(Name) != null;
            }
        }

        internal static void SetStartWithWindows(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(Name, "\"" + LaunchTarget + "\" --desktop-only");
                else key.DeleteValue(Name, false);
            }
        }

        internal static bool PortableAccepted
        {
            get { return Setting("Portable") == "1"; }
            set { SetSetting("Portable", value ? "1" : null); }
        }

        // Folders filed from the calendar ("이력") stay where they already are when the program moves into place.
        internal static string ArchiveFolder(string programDirectory)
        {
            var saved = Setting("ArchiveFolder");
            if (!String.IsNullOrEmpty(saved)) return saved;
            if (RunningInstalled)
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), Name, "이력");
            return Path.Combine(programDirectory, "이력");
        }

        internal static string ProgramDirectory()
        {
            var directory = new DirectoryInfo(Path.GetDirectoryName(CurrentExe));
            if (directory.Parent != null && directory.Name.Equals("dist", StringComparison.OrdinalIgnoreCase)) directory = directory.Parent;
            return directory.FullName;
        }

        internal static void CreateDesktopShortcut()
        {
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"), LaunchTarget);
        }

        internal static void Install(bool desktop, bool autoStart)
        {
            var current = ArchiveFolder(ProgramDirectory());
            if (!RunningInstalled && !File.Exists(InstalledExe) && System.IO.Directory.Exists(current)) SetSetting("ArchiveFolder", current);
            CloseRunning();
            System.IO.Directory.CreateDirectory(Directory);
            if (!RunningInstalled) CopyWhenFree(CurrentExe, InstalledExe);
            var menu = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");
            Shortcut(menu, InstalledExe);
            if (desktop) CreateDesktopShortcut();
            using (var key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", Name);
                key.SetValue("DisplayVersion", Version);
                key.SetValue("Publisher", Name);
                key.SetValue("DisplayIcon", InstalledExe + ",0");
                key.SetValue("InstallLocation", Directory);
                var uninstaller = Path.Combine(Directory, "Uninstall.exe");
                key.SetValue("UninstallString", File.Exists(uninstaller) ? "\"" + uninstaller + "\"" : "\"" + InstalledExe + "\" --uninstall");
                key.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
            SetStartWithWindows(autoStart);
        }

        internal static void Uninstall()
        {
            CloseRunning();
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                if (key != null) key.DeleteValue(Name, false);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
            foreach (var link in new[] {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk") })
                if (File.Exists(link)) File.Delete(link);
            if (!System.IO.Directory.Exists(Directory)) return;
            // Legacy self-installs may lack the Setup uninstaller. Remove only our executable after it exits.
            const string cleanup = "-NoProfile -NonInteractive -Command \"Wait-Process -Id ([int]$env:CTRLDESK_EXIT_PID) -ErrorAction SilentlyContinue; " +
                "$dir = [IO.Path]::Combine([Environment]::GetFolderPath('LocalApplicationData'),'Programs','CtrlDesk'); " +
                "[IO.File]::Delete([IO.Path]::Combine($dir,'CtrlDesk.exe')); " +
                "if ([IO.Directory]::Exists($dir) -and [IO.Directory]::GetFileSystemEntries($dir).Length -eq 0) { [IO.Directory]::Delete($dir,$false) }\"";
            var helper = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"), cleanup)
            {
                CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden
            };
            helper.EnvironmentVariables["CTRLDESK_EXIT_PID"] = Process.GetCurrentProcess().Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            using (Process.Start(helper)) { }
        }

        // A closing CtrlDesk releases its lock a moment before Windows lets go of the exe file, so wait for the old
        // process to end and retry the copy for a few seconds instead of failing on the first "file in use".
        private static void CopyWhenFree(string source, string target)
        {
            WaitForInstalledExit(target, 10000);
            for (var attempt = 0; ; attempt++)
            {
                try { File.Copy(source, target, true); return; }
                catch (IOException) { if (attempt >= 20) throw; }
                catch (UnauthorizedAccessException) { if (attempt >= 20) throw; }
                Thread.Sleep(500);
            }
        }

        private static void WaitForInstalledExit(string path, int timeout)
        {
            var mine = Process.GetCurrentProcess().Id;
            foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(path)))
            {
                using (process)
                {
                    try
                    {
                        if (process.Id == mine) continue;
                        if (!String.Equals(process.MainModule.FileName, path, StringComparison.OrdinalIgnoreCase)) continue;
                        process.WaitForExit(timeout);
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception) { }
                }
            }
        }

        // Asks a running calendar to exit and waits until it has released the single-instance lock.
        internal static void CloseRunning()
        {
            using (var exit = new EventWaitHandle(false, EventResetMode.AutoReset, ExitName))
            using (var instance = new Mutex(false, Program.InstanceName))
            {
                bool free;
                try { free = instance.WaitOne(0); }
                catch (AbandonedMutexException) { free = true; }
                if (!free)
                {
                    exit.Set();
                    try { free = instance.WaitOne(8000); }
                    catch (AbandonedMutexException) { free = true; }
                }
                if (!free) throw new InvalidOperationException("실행 중인 업무 달력을 닫지 못했어요. 알림 영역 아이콘에서 종료한 뒤 다시 시도하세요.");
                instance.ReleaseMutex();
            }
        }

        internal static string Setting(string name)
        {
            using (var key = Registry.CurrentUser.OpenSubKey(SettingsKey))
                return key == null ? null : key.GetValue(name) as string;
        }

        internal static void SetSetting(string name, string value)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(SettingsKey))
            {
                if (value == null) key.DeleteValue(name, false);
                else key.SetValue(name, value);
            }
        }

        internal static void Shortcut(string path, string target, bool archiveLink = false)
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) throw new IOException("Windows 바로가기 서비스를 사용할 수 없습니다.");
            var shell = Activator.CreateInstance(type);
            try
            {
                var link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path });
                try
                {
                    var kind = link.GetType();
                    kind.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
                    kind.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { Path.GetDirectoryName(target) });
                    kind.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { archiveLink ? "CtrlDesk 이력 원본" : "CtrlDesk 업무 달력" });
                    if(!archiveLink) kind.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { target + ",0" });
                    kind.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
                }
                finally { Marshal.FinalReleaseComObject(link); }
            }
            finally { Marshal.FinalReleaseComObject(shell); }
        }
    }

    internal enum SetupChoice { Cancel, Install, Portable }

    // First-run window shown when the exe runs from anywhere other than its installed place.
    internal sealed class SetupWindow : Window
    {
        private SetupChoice choice = SetupChoice.Cancel;

        private SetupWindow(bool update)
        {
            Title = "CtrlDesk 설치";
            Width = 430;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            FontFamily = Ui.Typeface;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            ShowInTaskbar = true;
            var body = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            var title = Ui.Text(update ? "CtrlDesk 업데이트" : "CtrlDesk 설치", 22, Ui.Ink, true);
            title.MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
            body.Children.Add(title);
            body.Children.Add(Line(update ? "설치된 CtrlDesk를 이 버전(" + Installation.Version + ")으로 바꿉니다. 일정과 설정은 그대로입니다." :
                "이 PC의 사용자 폴더에 설치합니다. 관리자 권한은 필요 없고, 일정과 설정은 그대로 이어집니다.", Ui.Dim));
            body.Children.Add(Line("설치 위치  " + Installation.Directory, Ui.Faint));
            var desktop = Check("바탕화면 바로가기 만들기", true);
            var start = Check("Windows 시작 시 자동 실행", update ? Installation.StartsWithWindows : true);
            body.Children.Add(desktop);
            body.Children.Add(start);
            var portable = Check("다음부터 묻지 않고 설치 없이 실행", false);
            var error = Line("", Ui.Accent);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            var install = Ui.Button(update ? "업데이트" : "설치", delegate
            {
                try
                {
                    Cursor = Cursors.Wait;
                    Installation.Install(desktop.IsChecked == true, start.IsChecked == true);
                    choice = SetupChoice.Install;
                    Close();
                }
                catch (Exception e)
                {
                    Cursor = null;
                    error.Text = e is InvalidOperationException ? e.Message : "설치하지 못했어요. " + e.Message;
                }
            }, Ui.Accent, Ui.AccentInk);
            install.IsDefault = true;
            var later = Ui.Button("설치 없이 실행", delegate
            {
                if (portable.IsChecked == true) Installation.PortableAccepted = true;
                choice = SetupChoice.Portable;
                Close();
            }, Ui.Raised, Ui.Ink);
            later.Margin = new Thickness(8, 0, 0, 0);
            var cancel = Ui.Button("닫기", delegate { Close(); }, null, Ui.Dim);
            cancel.Margin = new Thickness(8, 0, 0, 0);
            actions.Children.Add(install);
            actions.Children.Add(later);
            actions.Children.Add(cancel);
            if (!update) body.Children.Add(portable);
            body.Children.Add(error);
            body.Children.Add(actions);
            Content = new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14), Child = body };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }

        internal static SetupChoice Ask(bool update)
        {
            var window = new SetupWindow(update);
            window.ShowDialog();
            return window.choice;
        }

        private static TextBlock Line(string text, Brush color)
        {
            var line = Ui.Text(text, 12, color);
            line.TextWrapping = TextWrapping.Wrap;
            line.Margin = new Thickness(0, 8, 0, 0);
            return line;
        }

        private static CheckBox Check(string text, bool on)
        {
            return new CheckBox { Content = text, IsChecked = on, Foreground = Ui.Ink, FontSize = 13, Margin = new Thickness(0, 10, 0, 0) };
        }
    }
}
