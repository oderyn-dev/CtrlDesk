using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WorkCalendar
{
    internal sealed class PlannerCopy
    {
        internal string Name;
        internal string Digest;
        internal string OriginalDigest;
        internal DateTime SavedUtc;
        internal int Appointments, Tasks, Minutes;
        internal string Counts
        {
            get { return String.Format("일정 {0}   ·   할 일 {1}   ·   회의록 {2}", Appointments, Tasks, Minutes); }
        }
    }

    internal sealed partial class PlannerStore
    {
        private const string Stamp = "yyyyMMdd-HHmmssfffffff";
        private string diskDigest;
        private bool observedPrimary;
        internal bool HasRecoveryCopies { get; private set; }
        internal string RecoveryWarning { get; private set; }
        private string CopiesFolder { get { return path + ".recovery"; } }

        private static string Digest(byte[] bytes)
        {
            if (bytes == null) return null;
            using (var hash = SHA256.Create()) return Convert.ToBase64String(hash.ComputeHash(bytes));
        }

        private static byte[] ReadExisting(string name)
        {
            try { return File.ReadAllBytes(name); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
        }

        private static PlannerDocument DecodePlanner(byte[] bytes)
        {
            PlannerDocument loaded;
            using (var input = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true))
                loaded = CloudJson.Read<PlannerDocument>(input.ReadToEnd());
            if (loaded == null || (loaded.Appointments == null && loaded.Tasks == null)) throw new InvalidDataException();
            loaded.Appointments = loaded.Appointments ?? new PlannerAppointment[0];
            loaded.Tasks = loaded.Tasks ?? new PlannerTask[0];
            loaded.Colors = loaded.Colors ?? new Dictionary<string, string>();
            ValidateTransfer(loaded);
            return loaded;
        }

        private void LoadFromDisk()
        {
            undo = null;
            Problem = null;
            RecoveryWarning = null;
            HasRecoveryCopies = false;
            byte[] bytes;
            try { bytes = ReadExisting(path); }
            catch (IOException) { Problem = "일정 파일을 열 수 없습니다. 잠시 후 다시 읽어 주세요."; return; }
            catch (UnauthorizedAccessException) { Problem = "일정 파일의 읽기 권한을 확인한 뒤 다시 읽어 주세요."; return; }
            diskDigest = Digest(bytes);
            if (bytes != null)
            {
                observedPrimary = true;
                try { Publish(DecodePlanner(bytes)); return; }
                catch (Exception) { Problem = "저장된 일정 파일을 읽을 수 없습니다."; }
            }
            HasRecoveryCopies = RecoveryCopies(CalendarAudience.All).Length > 0;
            if (bytes == null)
            {
                try
                {
                    if (HasRecoveryCopies || CopyNames().Length > 0)
                        Problem = HasRecoveryCopies ? "일정 파일을 찾을 수 없습니다." : "일정 파일과 정상 사본을 아직 읽을 수 없습니다.";
                }
                catch (IOException) { Problem = "일정 사본 폴더를 읽을 수 없습니다."; }
                catch (UnauthorizedAccessException) { Problem = "일정 사본 폴더의 읽기 권한을 확인하세요."; }
            }
            if (bytes == null && Problem == null && observedPrimary)
                Problem = "열어 둔 일정 파일을 찾을 수 없습니다. 파일 위치를 확인하세요.";
        }

        internal void RetryPlanner()
        {
            LoadFromDisk();
            if (Changed != null) Changed(this, EventArgs.Empty);
        }

        private FileStream LockPlanner()
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(directory);
            return new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None, 4096, FileOptions.DeleteOnClose);
        }

        private static void ReplaceBytes(string name, byte[] data, bool exists, string preserve)
        {
            var stage = name + "." + Guid.NewGuid().ToString("N") + ".pending";
            try
            {
                using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    file.Write(data, 0, data.Length);
                    file.Flush(true);
                }
                if (exists) File.Replace(stage, name, preserve);
                else File.Move(stage, name);
            }
            finally
            {
                try { File.Delete(stage); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private void WritePlanner(PlannerDocument next)
        {
            var bytes = new UTF8Encoding(false).GetBytes(CloudJson.Write(next));
            using (LockPlanner())
            {
                var current = ReadExisting(path);
                if (Digest(current) != diskDigest)
                {
                    RetryPlanner();
                    throw new PlannerInputException(Problem ?? "다른 곳에서 저장한 일정을 다시 읽었습니다. 변경 사항을 확인하고 다시 저장하세요.");
                }
                ReplaceBytes(path, bytes, current != null, null);
                diskDigest = Digest(bytes);
                observedPrimary = true;
                RecoveryWarning = null;
                try { RememberPlanner(bytes, DateTime.UtcNow); }
                catch (IOException) { WarnAboutCopy(); }
                catch (UnauthorizedAccessException) { WarnAboutCopy(); }
                catch (CryptographicException) { WarnAboutCopy(); }
            }
        }

        private void WarnAboutCopy()
        {
            RecoveryWarning = "일정은 저장했습니다. 자동 복구 사본의 저장 공간과 권한을 확인하세요.";
        }

        private static bool CopyDate(string name, out DateTime utc)
        {
            utc = default(DateTime);
            if (String.IsNullOrEmpty(name) || name.Length != 23 + 32 + 4 || name[22] != '-' ||
                !name.EndsWith(".cds", StringComparison.Ordinal)) return false;
            Guid unique;
            return Guid.TryParseExact(name.Substring(23, 32), "N", out unique) &&
                DateTime.TryParseExact(name.Substring(0, 22), Stamp, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out utc);
        }

        private string[] CopyNames()
        {
            try
            {
                if (File.Exists(CopiesFolder)) return new string[0];
                return Directory.GetFiles(CopiesFolder, "*.cds").Select(Path.GetFileName)
                    .Where(n => { DateTime time; return CopyDate(n, out time); })
                    .OrderByDescending(n => n, StringComparer.Ordinal).ToArray();
            }
            catch (DirectoryNotFoundException) { return new string[0]; }
        }

        internal void RememberPlanner(byte[] bytes, DateTime utc)
        {
            Directory.CreateDirectory(CopiesFolder);
            var names = CopyNames();
            DateTime previous;
            var second = utc.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            var recent = names.FirstOrDefault(n => n.StartsWith(second, StringComparison.Ordinal));
            if (CopyDate(recent, out previous) && previous >= utc) utc = previous.AddTicks(1);
            var name = utc.ToString(Stamp, CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N") + ".cds";
            var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
            ReplaceBytes(Path.Combine(CopiesFolder, name), encrypted, false, null);
            // Keep distinct editing days even when one meeting is edited many times today.
            var ordered = names.Concat(new[] { name }).OrderByDescending(n => n, StringComparer.Ordinal).ToArray();
            var keep = new HashSet<string>(ordered.GroupBy(n => { DateTime saved; CopyDate(n, out saved); return saved.ToLocalTime().Date; }).Take(7).SelectMany(g => g.Take(2)));
            foreach (var older in ordered.Where(n => !keep.Contains(n))) File.Delete(Path.Combine(CopiesFolder, older));
        }

        private PlannerCopy DescribeCopy(string name, DateTime utc, byte[] encrypted, PlannerDocument doc, CalendarAudience view)
        {
            var visible = new HashSet<string>(doc.Appointments.Select(a => a.ToEntry())
                .Where(e => CalendarVisibility.Details(view, e)).Select(e => e.Id));
            var minutes = doc.Meetings ?? new MeetingRecord[0];
            return new PlannerCopy {
                Name = name, OriginalDigest = diskDigest, Digest = Digest(encrypted), SavedUtc = utc, Appointments = visible.Count,
                Tasks = doc.Tasks.Count(t => CalendarVisibility.Includes(view, t.ToEntry().Activity)),
                Minutes = view == CalendarAudience.All ? minutes.Length : minutes.Count(m => visible.Contains(RecurringPlan.SeriesId(m.EventId)))
            };
        }

        internal PlannerCopy[] RecoveryCopies(CalendarAudience view)
        {
            var list = new List<PlannerCopy>();
            string[] names;
            try { names = CopyNames(); }
            catch (IOException) { return list.ToArray(); }
            catch (UnauthorizedAccessException) { return list.ToArray(); }
            foreach (var name in names)
            {
                try
                {
                    var encrypted = File.ReadAllBytes(Path.Combine(CopiesFolder, name));
                    var doc = DecodePlanner(ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser));
                    DateTime utc;
                    if (CopyDate(name, out utc)) list.Add(DescribeCopy(name, utc, encrypted, doc, view));
                }
                catch (Exception) { continue; } // A single damaged or inaccessible copy must not hide older copies.
            }
            return list.ToArray();
        }

        internal bool RestorePlanner(PlannerCopy selected)
        {
            DateTime stamp;
            if (selected == null || selected.OriginalDigest != diskDigest || !CopyDate(selected.Name, out stamp) || Problem == null || !HasRecoveryCopies)
                throw new PlannerInputException("복구할 사본을 다시 선택하세요.");
            bool restored = false;
            using (LockPlanner())
            {
                var current = ReadExisting(path);
                if (Digest(current) != diskDigest)
                {
                    RetryPlanner();
                    if (Problem != null) throw new PlannerInputException("원본 파일이 변경되었습니다. 사본 목록을 다시 확인하세요.");
                }
                else
                {
                    var ciphertext = File.ReadAllBytes(Path.Combine(CopiesFolder, selected.Name));
                    if (Digest(ciphertext) != selected.Digest) throw new PlannerInputException("사본이 변경되었습니다. 목록에서 다시 선택하세요.");
                    byte[] bytes;
                    PlannerDocument next;
                    try
                    {
                        bytes = ProtectedData.Unprotect(ciphertext, null, DataProtectionScope.CurrentUser);
                        next = DecodePlanner(bytes);
                    }
                    catch (Exception) { throw new PlannerInputException("이 사본을 읽을 수 없습니다. 다른 사본을 선택하세요."); }
                    var preserved = current == null ? null : Path.Combine(CopiesFolder, "damaged-" + Guid.NewGuid().ToString("N") + ".json");
                    ReplaceBytes(path, bytes, current != null, preserved);
                    diskDigest = Digest(bytes);
                    observedPrimary = true;
                    HasRecoveryCopies = false;
                    Problem = RecoveryWarning = null;
                    undo = null;
                    Publish(next);
                    restored = true;
                }
            }
            if (restored && Changed != null) Changed(this, EventArgs.Empty);
            return restored;
        }
    }
}
