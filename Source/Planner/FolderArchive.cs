using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace WorkCalendar
{
    internal sealed class FolderImportResult
    {
        internal int Added;
        internal readonly List<string> Paths = new List<string>();
        internal readonly List<string> Errors = new List<string>();
    }

    internal sealed class FolderArchive
    {
        internal const string PendingFolder = ".pending";
        private const uint NameSurrogate = 0x20000000;
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly object copyLock = new object();
        internal object TransferLock { get { return copyLock; } }
        internal readonly System.Threading.SemaphoreSlim PortableGate = new System.Threading.SemaphoreSlim(1, 1);
        internal readonly string Root;
        internal event EventHandler Changed;

        private FileSystemWatcher watcher;
        private System.Threading.Timer settle;

        internal FolderArchive(string root)
        {
            Root = Path.GetFullPath(root);
        }

        // Follows changes made in File Explorer (deleting or adding inside a day folder) so the date badges stay current.
        internal void Watch()
        {
            if (watcher != null) return;
            try
            {
                Directory.CreateDirectory(Root);
                settle = new System.Threading.Timer(delegate
                {
                    var changed = Changed;
                    if (changed != null) changed(this, EventArgs.Empty);
                }, null, System.Threading.Timeout.Infinite, System.Threading.Timeout.Infinite);
                watcher = new FileSystemWatcher(Root) { IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName };
                FileSystemEventHandler later = delegate(object sender, FileSystemEventArgs e)
                {
                    if (e.FullPath.IndexOf(PendingFolder, StringComparison.OrdinalIgnoreCase) >= 0) return;
                    settle.Change(400, System.Threading.Timeout.Infinite);
                };
                watcher.Created += later;
                watcher.Deleted += later;
                watcher.Renamed += delegate(object sender, RenamedEventArgs e) { later(sender, e); };
                watcher.EnableRaisingEvents = true;
            }
            catch (IOException) { watcher = null; }
            catch (UnauthorizedAccessException) { watcher = null; }
            catch (ArgumentException) { watcher = null; }
        }

        private string MonthPath(DateTime day)
        {
            return Path.Combine(YearPath(day), day.Month.ToString(Invariant) + "월");
        }

        private string YearPath(DateTime day)
        {
            return Path.Combine(Root, day.Year.ToString("0000", Invariant) + "년");
        }

        internal string DayPath(DateTime day)
        {
            return Path.Combine(MonthPath(day), day.ToString("M'월'd'일'", Invariant));
        }

        // When true, every day of an ISO week shares one folder: 이력\2026년\48W (11.23~11.29).
        internal bool ByWeek { get; set; }
        internal bool LinkImports { get; set; }

        internal string WeekPath(DateTime day)
        {
            int year;
            var monday = CalendarView.Monday(day);
            var number = CalendarView.IsoWeek(monday, out year);
            return Path.Combine(Root, year.ToString("0000", Invariant) + "년",
                number.ToString("00", Invariant) + "W (" + monday.ToString("M.d", Invariant) + "~" + monday.AddDays(6).ToString("M.d", Invariant) + ")");
        }

        // The folder that files dropped on this date go to under the current setting.
        internal string FolderPath(DateTime day)
        {
            return ByWeek ? WeekPath(day) : DayPath(day);
        }

        internal string[] NamesOn(DateTime day)
        {
            return NamesOn(day, ByWeek);
        }

        internal string[] NamesOn(DateTime day, bool byWeek)
        {
            try
            {
                var path = byWeek ? WeekPath(day) : DayPath(day);
                return Directory.Exists(path)
                    ? Directory.GetFileSystemEntries(path).Select(Path.GetFileName).OrderBy(name => name, StringComparer.CurrentCultureIgnoreCase).ToArray()
                    : new string[0];
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        internal async Task<FolderImportResult> ImportAsync(DateTime day, string[] sources)
        {
            return await ImportAsync(day, sources, ByWeek, LinkImports);
        }

        internal async Task<FolderImportResult> ImportAsync(DateTime day, string[] sources, bool byWeek, bool link = false)
        {
            var result = await Task.Run(() =>
            {
                lock (copyLock)
                {
                    var imported = new FolderImportResult();
                    foreach (var source in sources.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        try { imported.Paths.Add(CopyOne(day, source, byWeek, link)); imported.Added++; }
                        catch (Exception error)
                        {
                            if (!(error is IOException || error is UnauthorizedAccessException ||
                                error is Win32Exception || error is ArgumentException || error is NotSupportedException ||
                                error is COMException || error is System.Reflection.TargetInvocationException))
                                throw;
                            imported.Errors.Add(DescribeError(source, error));
                        }
                    }
                    return imported;
                }
            });
            if (result.Added > 0) NotifyStoredFile();
            return result;
        }

        internal void NotifyStoredFile()
        {
            var changed = Changed;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        internal void OpenDay(DateTime day)
        {
            OpenDay(day, ByWeek);
        }

        internal void OpenDay(DateTime day, bool byWeek)
        {
            var path = EnsureFolder(day, byWeek).FullName;
            using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { }
        }

        internal static string DestinationLabel(DateTime day, bool byWeek, bool link)
        {
            int year;
            var group = byWeek ? CalendarView.IsoWeek(day, out year) + "W" : day.ToString("M월 d일", Invariant);
            return group + (link ? " · 원본 바로가기" : " · 사본 보관");
        }

        internal string KeepDrawing(DateTime day, string source, MeetingEvidence reference, System.Threading.CancellationToken cancel, out bool created)
        {
            lock (copyLock)
            {
                created = false;
                if (IsWithin(source, Root))
                {
                    for (var dir = new FileInfo(source).Directory; dir != null && IsWithin(dir.FullName,Root); dir = dir.Parent)
                    {
                        if (String.Equals(dir.Name, PendingFolder, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("임시 보관 중인 파일은 연결할 수 없습니다.");
                        CheckLink(dir);
                    }
                    return source;
                }
                var folder = EnsureFolder(day, ByWeek);
                foreach (var file in folder.EnumerateFiles())
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!DrawingFiles.RelatedName(file.Name, reference) &&
                        !String.Equals(DrawingFiles.OriginalName(file.Name), DrawingFiles.OriginalName(source), StringComparison.OrdinalIgnoreCase)) continue;
                    try { using (DrawingFiles.OpenVerified(reference,file.FullName,cancel)) return file.FullName; }
                    catch (Exception e) { if (!DrawingFiles.ReadFailure(e)) throw; }
                }
                cancel.ThrowIfCancellationRequested();
                var destination = CopyOne(day, source, ByWeek, false);
                created = true;
                return destination;
            }
        }

        private DirectoryInfo EnsureFolder(DateTime day, bool byWeek)
        {
            EnsureDirectory(Root);
            var folder = byWeek ? WeekPath(day) : DayPath(day);
            var parent = Path.GetDirectoryName(folder);
            if (!byWeek)
            {
                EnsureDirectory(YearPath(day));
                EnsureDirectory(MonthPath(day));
            }
            else EnsureDirectory(parent);
            return EnsureDirectory(folder);
        }

        private string CopyOne(DateTime day, string path, bool byWeek, bool link)
        {
            var folder = Directory.Exists(path) ? new DirectoryInfo(path) : null;
            if (folder == null && !File.Exists(path)) throw new FolderCopyException("파일이나 폴더를 찾을 수 없어요.");
            var source = (FileSystemInfo)folder ?? new FileInfo(path);
            if (folder != null && folder.Parent == null)
                throw new FolderCopyException("드라이브 안에 있는 파일이나 폴더를 선택하세요.");
            if (folder != null && IsWithin(Root, source.FullName))
                throw new FolderCopyException("이력 폴더나 그 상위 폴더는 보관할 수 없어요.");
            CheckLink(source);
            EnsureDirectory(Root);
            var pending = EnsureDirectory(Path.Combine(Root, PendingFolder));
            if ((pending.Attributes & FileAttributes.Hidden) == 0)
                pending.Attributes |= FileAttributes.Hidden;

            var marker = Guid.NewGuid().ToString("N");
            var staging = Path.Combine(pending.FullName, marker + (link ? ".lnk" : ""));
            try
            {
                if(link)
                {
                    Installation.Shortcut(staging, source.FullName, true);
                    return MoveToFreeName(staging, EnsureFolder(day,byWeek).FullName, source.Name+".lnk", false);
                }
                if (folder != null)
                    CopyTree(folder, staging, marker);
                else
                    File.Copy(source.FullName, staging);
                return MoveToFreeName(staging, EnsureFolder(day, byWeek).FullName, source.Name, folder != null);
            }
            finally { RemoveIncompleteCopy(staging); }
        }

        private static void CopyTree(DirectoryInfo source, string destination, string marker)
        {
            Directory.CreateDirectory(destination);
            foreach (var item in source.EnumerateFileSystemInfos())
            {
                if (item.Name.Equals(marker, StringComparison.OrdinalIgnoreCase))
                    throw new FolderCopyException("이력 폴더가 포함된 상위 폴더는 보관할 수 없어요.");
                CheckLink(item);
                var target = Path.Combine(destination, item.Name);
                var subfolder = item as DirectoryInfo;
                if (subfolder != null)
                    CopyTree(subfolder, target, marker);
                else
                    File.Copy(item.FullName, target);
            }
            Directory.SetLastWriteTimeUtc(destination, source.LastWriteTimeUtc);
        }

        private static string MoveToFreeName(string staging, string parent, string name, bool folder)
        {
            var extension = folder ? "" : Path.GetExtension(name);
            if (extension.Length == name.Length || extension.Length > 40) extension = "";
            var stem = name.Substring(0, name.Length - extension.Length);
            for (var number = 1; ; number++)
            {
                var suffix = number == 1 ? "" : " (" + number.ToString(Invariant) + ")";
                var path = Path.Combine(parent, stem.Substring(0, Math.Min(stem.Length, 255 - suffix.Length - extension.Length)) +
                    suffix + extension);
                if (Directory.Exists(path) || File.Exists(path)) continue;
                try
                {
                    if (folder) Directory.Move(staging, path);
                    else File.Move(staging, path);
                    return path;
                }
                catch (IOException)
                {
                    if (!Directory.Exists(path) && !File.Exists(path)) throw;
                }
            }
        }

        private static DirectoryInfo EnsureDirectory(string path)
        {
            var directory = Directory.CreateDirectory(path);
            CheckLink(directory);
            return directory;
        }

        internal static bool IsWithin(string candidate, string parent)
        {
            var basis = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return candidate.Equals(basis, StringComparison.OrdinalIgnoreCase) ||
                candidate.StartsWith(basis + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        private static void RemoveIncompleteCopy(string staging)
        {
            try
            {
                if (File.Exists(staging))
                {
                    var file = new FileInfo(staging);
                    if (file.IsReadOnly) file.IsReadOnly = false;
                    file.Delete();
                }
                else if (Directory.Exists(staging))
                {
                    foreach (var file in new DirectoryInfo(staging).EnumerateFiles("*", SearchOption.AllDirectories))
                        if (file.IsReadOnly) file.IsReadOnly = false;
                    Directory.Delete(staging, true);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static string DescribeError(string path, Exception error)
        {
            var trimmed = (path ?? "").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var name = trimmed.Substring(trimmed.LastIndexOfAny(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }) + 1);
            string reason;
            if (error is FolderCopyException) reason = error.Message;
            else if (error is UnauthorizedAccessException) reason = "폴더나 파일을 읽거나 저장할 권한이 없어요.";
            else if (error is PathTooLongException) reason = "폴더 또는 파일 경로가 너무 길어요.";
            else reason = "복사할 수 없어요. 경로나 사용 중인 파일을 확인하세요.";
            return UnifiedSearch.Join(name, reason);
        }

        internal static void CheckLink(FileSystemInfo entry)
        {
            if ((entry.Attributes & FileAttributes.ReparsePoint) == 0) return;
            FindData data;
            var search = FindFirstFile(entry.FullName, out data);
            if (search == new IntPtr(-1)) throw new Win32Exception();
            FindClose(search);
            // Links can point outside the chosen folder. On-demand file contents can be copied normally.
            if ((data.Attributes & FileAttributes.ReparsePoint) != 0 && (data.Tag & NameSurrogate) != 0)
                throw new FolderCopyException("연결된 폴더나 파일이 있어요 · " + entry.Name);
        }

        private sealed class FolderCopyException : IOException
        {
            internal FolderCopyException(string message) : base(message) { }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FindData
        {
            internal FileAttributes Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Creation, LastAccess, LastWrite;
            internal uint SizeHigh, SizeLow, Tag, Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] internal string AlternateName;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr FindFirstFile(string path, out FindData data);

        [DllImport("kernel32.dll")]
        private static extern bool FindClose(IntPtr handle);
    }
}
