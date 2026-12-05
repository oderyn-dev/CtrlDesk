using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace CtrlDesk
{
    internal sealed class PortableFile
    {
        public string Path { get; set; }
        public string Hash { get; set; }
        public long Bytes { get; set; }
        public long? ModifiedUtcTicks { get; set; }
    }

    internal sealed class PortableCatalog
    {
        public string Format { get; set; }
        public int Version { get; set; }
        public string PlannerHash { get; set; }
        public string[] Folders { get; set; }
        public PortableFile[] Files { get; set; }
        public string[] Missing { get; set; }
    }

    internal sealed class RestoreResult
    {
        internal int Records, Added, Reused, Renamed, Reconnected;
        internal string[] Unresolved = new string[0];
    }

    internal sealed class PortableBackup
    {
        private const string Format = "CtrlDesk portable calendar";
        private const int MetadataLimit = 16 * 1024 * 1024;
        private static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal readonly PlannerDocument Planner;
        internal readonly PortableCatalog Catalog;
        private readonly string path, fingerprint;

        private PortableBackup(string path, PlannerDocument planner, PortableCatalog catalog, string fingerprint)
        {
            this.path = path;
            Planner = planner;
            Catalog = catalog;
            this.fingerprint = fingerprint;
        }

        internal string Counts
        {
            get { return String.Format(CultureInfo.CurrentCulture, "일정 {0:N0} · 할 일 {1:N0} · 회의록 {2:N0} · 파일 {3:N0}",
                Planner.Appointments.Length, Planner.Tasks.Length, (Planner.Meetings ?? new MeetingRecord[0]).Length, Catalog.Files.Length); }
        }

        internal string Contents
        {
            get
            {
                var bytes = Catalog.Files.Sum(f => f.Bytes);
                var size = bytes < 1024 ? bytes + " B" : bytes < 1024 * 1024 ? (bytes / 1024d).ToString("N1") + " KB" : (bytes / 1048576d).ToString("N1") + " MB";
                var links = Catalog.Files.Count(f => IsShortcut(f.Path));
                if (Catalog.Version == 0) return "기존 JSON · 기록만 복원";
                return size + " · 폴더 " + Catalog.Folders.Length + "개" + (links == 0 ? "" : " · 바로가기 " + links + "개 (원본 별도)");
            }
        }

        private static bool IsShortcut(string name)
        {
            return name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".url", StringComparison.OrdinalIgnoreCase);
        }

        internal static async Task<PortableBackup> ExportAsync(PlannerStore store, FolderArchive archive, string destination)
        {
            var final = Path.GetFullPath(destination);
            if (store.IsPlannerFile(final) || FolderArchive.IsWithin(final, archive.Root))
                throw new PlannerInputException("이력 폴더와 일정 원본 밖에 백업 파일을 저장하세요.");
            if (!Paths.Equals(Path.GetExtension(final), ".zip")) throw new PlannerInputException("백업 파일 이름을 .zip으로 저장하세요.");
            await archive.PortableGate.WaitAsync();
            try
            {
                var snapshot = store.TransferSnapshot();
                return await Task.Run(() => WriteArchive(snapshot, archive, final));
            }
            finally { archive.PortableGate.Release(); }
        }

        private static PortableBackup WriteArchive(PlannerDocument snapshot, FolderArchive archive, string final)
        {
            lock (archive.TransferLock)
            {
                var pending = final + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    using (var output = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
                    {
                        var files = new List<PortableFile>();
                        var folders = new List<string>();
                        if (Directory.Exists(archive.Root)) AddDirectory(zip, new DirectoryInfo(archive.Root), "", folders, files);
                        var byName = files.ToDictionary(f => f.Path, Paths);
                        var byHash = files.Where(f => !IsShortcut(f.Path)).ToLookup(f => f.Hash, Paths);
                        var missing = new List<string>();
                        foreach (var e in Evidence(snapshot))
                        {
                            var rel = Relative(archive.Root, e.ArchivedPath);
                            PortableFile f;
                            f = null;
                            if (rel != null) byName.TryGetValue(rel, out f);
                            if (f == null || IsShortcut(f.Path) || !String.IsNullOrEmpty(e.Digest) && !Paths.Equals(f.Hash, e.Digest))
                                f = FindMovedCopy(e, byHash);
                            if (f == null)
                            {
                                missing.Add(e.FileName + (rel != null && byName.ContainsKey(rel) ? " · 고정 판본 불일치" : " · 보관 사본 없음"));
                                e.ArchivedPath = null;
                            }
                            else { e.ArchivedPath = f.Path; e.Digest = f.Hash; }
                        }
                        var record = WriteText(zip, "planner.json", CloudJson.Write(snapshot));
                        var catalog = new PortableCatalog { Format = Format, Version = 1, Files = files.ToArray(),
                            Folders = folders.ToArray(), Missing = missing.ToArray(), PlannerHash = Hash(record) };
                        WriteText(zip, "manifest.json", CloudJson.Write(catalog));
                    }
                    var preview = Inspect(pending);
                    LocalFile.Commit(pending, final);
                    return new PortableBackup(final, preview.Planner, preview.Catalog, preview.fingerprint);
                }
                finally { if (File.Exists(pending)) File.Delete(pending); }
            }
        }

        private static void AddDirectory(ZipArchive zip, DirectoryInfo directory, string prefix, List<string> folders, List<PortableFile> files)
        {
            FolderArchive.CheckLink(directory);
            foreach (var entry in directory.EnumerateFileSystemInfos().OrderBy(x => x.Name, Paths))
            {
                if (prefix.Length == 0 && Paths.Equals(entry.Name, FolderArchive.PendingFolder)) continue;
                FolderArchive.CheckLink(entry);
                var rel = prefix.Length == 0 ? entry.Name : prefix + "/" + entry.Name;
                CheckPath(rel);
                var dir = entry as DirectoryInfo;
                if (dir != null) { folders.Add(rel); AddDirectory(zip, dir, rel, folders, files); continue; }
                using (var input = File.OpenRead(entry.FullName))
                using (var output = zip.CreateEntry("files/" + rel, CompressionLevel.Fastest).Open())
                {
                    var length = input.Length;
                    files.Add(new PortableFile { Path = rel, Bytes = length, ModifiedUtcTicks = entry.LastWriteTimeUtc.Ticks,
                        Hash = CopyVerified(input, output, length) });
                }
            }
        }

        private static IEnumerable<MeetingEvidence> Evidence(PlannerDocument document)
        {
            return (document.Meetings ?? new MeetingRecord[0]).SelectMany(m => m.Files ?? new MeetingEvidence[0]);
        }

        private static PortableFile FindMovedCopy(MeetingEvidence evidence, ILookup<string,PortableFile> byHash)
        {
            if (String.IsNullOrEmpty(evidence.Digest)) return null;
            var copies = byHash[evidence.Digest].ToArray();
            if (copies.Length == 1) return copies[0];
            var previous = (evidence.ArchivedPath ?? "").Replace('\\','/');
            var sameLocation = copies.FirstOrDefault(f => previous.EndsWith("/" + f.Path, StringComparison.OrdinalIgnoreCase));
            if (sameLocation != null) return sameLocation;
            var sameName = copies.Where(f => Paths.Equals(Path.GetFileName(f.Path), evidence.FileName)).ToArray();
            return sameName.Length == 1 ? sameName[0] : null;
        }

        private static RestoreResult RelinkLegacy(PlannerDocument planner, FolderArchive archive)
        {
            var evidence = Evidence(planner).ToArray();
            var names = new HashSet<string>(evidence.Where(f => !String.IsNullOrEmpty(f.Digest)).Select(f => f.FileName), Paths);
            var candidates = new List<PortableFile>();
            if (names.Count > 0 && Directory.Exists(archive.Root))
            {
                var queue = new Stack<DirectoryInfo>();
                queue.Push(new DirectoryInfo(archive.Root));
                while (queue.Count > 0)
                {
                    var dir = queue.Pop();
                    FolderArchive.CheckLink(dir);
                    foreach (var child in dir.EnumerateFileSystemInfos())
                    {
                        if (Paths.Equals(child.Name, FolderArchive.PendingFolder)) continue;
                        var sub = child as DirectoryInfo;
                        if (sub != null) { queue.Push(sub); continue; }
                        var originalName = DrawingFiles.OriginalName(child.Name);
                        if ((!names.Contains(child.Name) && !names.Contains(originalName)) || IsShortcut(child.Name)) continue;
                        FolderArchive.CheckLink(child);
                        candidates.Add(new PortableFile { Path = Relative(archive.Root, child.FullName), Hash = ProjectDesk.Digest(child.FullName) });
                    }
                }
            }
            var byHash = candidates.ToLookup(c => c.Hash, Paths);
            var result = new RestoreResult();
            var missing = new List<string>();
            foreach (var item in evidence)
            {
                var found = FindMovedCopy(item, byHash);
                if (found == null) missing.Add(item.FileName);
                else { item.ArchivedPath = Path.Combine(archive.Root,found.Path.Replace('/',Path.DirectorySeparatorChar)); result.Reconnected++; }
            }
            result.Unresolved = missing.ToArray();
            return result;
        }

        private static string Relative(string root, string file)
        {
            if (String.IsNullOrWhiteSpace(file) || !Path.IsPathRooted(file)) return null;
            var prefix = root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            var full = Path.GetFullPath(file);
            return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full.Substring(prefix.Length).Replace('\\','/') : null;
        }

        private static void CheckPath(string name)
        {
            if (String.IsNullOrEmpty(name) || name.IndexOf('\\') >= 0 || name.Split('/').Any(s =>
                s.Length == 0 || s.Length > 255 || s.EndsWith(".") || s.EndsWith(" ") || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                System.Text.RegularExpressions.Regex.IsMatch(s.Split('.')[0], @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                || Paths.Equals(name.Split('/')[0], FolderArchive.PendingFolder))
                throw new InvalidDataException("백업에서 사용할 수 없는 이력 경로를 발견했습니다.");
        }

        private static byte[] WriteText(ZipArchive zip, string name, string value)
        {
            var bytes = Utf8.GetBytes(value);
            if (bytes.Length > MetadataLimit) throw new InvalidDataException("기록 목록이 너무 큽니다. 이력 폴더를 별도로 복사하세요.");
            using (var output = zip.CreateEntry(name, CompressionLevel.Fastest).Open()) output.Write(bytes, 0, bytes.Length);
            return bytes;
        }

        private static byte[] ReadMetadata(ZipArchive zip, string name)
        {
            var entry = zip.GetEntry(name);
            if (entry == null || entry.Length > MetadataLimit) throw new InvalidDataException("CtrlDesk 백업의 기록 목록을 읽을 수 없습니다.");
            using (var input = entry.Open())
            {
                var data = new byte[(int)entry.Length];
                int done = 0;
                while (done < data.Length)
                {
                    int n = input.Read(data, done, data.Length - done);
                    if (n == 0) throw new EndOfStreamException();
                    done += n;
                }
                if (input.ReadByte() != -1) throw new InvalidDataException("기록 목록 크기가 다릅니다.");
                return data;
            }
        }

        private static string Hash(byte[] data)
        {
            using (var algorithm = SHA256.Create()) return BitConverter.ToString(algorithm.ComputeHash(data)).Replace("-", "");
        }

        private static string CopyVerified(Stream input, Stream output, long expected)
        {
            using (var algorithm = SHA256.Create())
            {
                var buffer = new byte[81920];
                int read;
                long total = 0;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    total += read;
                    if (total > expected) throw new InvalidDataException("보관 파일 크기가 기록과 다릅니다.");
                    algorithm.TransformBlock(buffer, 0, read, buffer, 0);
                    output.Write(buffer, 0, read);
                }
                if (total != expected) throw new InvalidDataException("보관 파일이 끝까지 복사되지 않았습니다.");
                algorithm.TransformFinalBlock(buffer, 0, 0);
                return BitConverter.ToString(algorithm.Hash).Replace("-", "");
            }
        }

        internal static PortableBackup Inspect(string path)
        {
            if (Paths.Equals(Path.GetExtension(path), ".json"))
            {
                if (new FileInfo(path).Length > MetadataLimit) throw new InvalidDataException("기록 목록이 너무 큽니다.");
                var raw = File.ReadAllBytes(path);
                var planner = CloudJson.Read<PlannerDocument>(Utf8.GetString(raw).TrimStart('\uFEFF'));
                // Older JSON files may predate tasks, meetings or color annotations.
                if (planner != null && (planner.Appointments != null || planner.Tasks != null))
                {
                    planner.Appointments = planner.Appointments ?? new PlannerAppointment[0];
                    planner.Tasks = planner.Tasks ?? new PlannerTask[0];
                }
                PlannerStore.ValidateTransfer(planner);
                var missing = new List<string>();
                foreach (var f in Evidence(planner)) { missing.Add(f.FileName); f.ArchivedPath = null; }
                return new PortableBackup(path, planner, new PortableCatalog { Folders = new string[0], Files = new PortableFile[0],
                    Missing = missing.ToArray(), Version = 0 }, Hash(raw));
            }
            using (var file = File.OpenRead(path))
            using (var zip = new ZipArchive(file, ZipArchiveMode.Read)) return Read(path, zip);
        }

        private static PortableBackup Read(string path, ZipArchive zip)
        {
            var manifest = ReadMetadata(zip, "manifest.json");
            var records = ReadMetadata(zip, "planner.json");
            var catalog = CloudJson.Read<PortableCatalog>(Utf8.GetString(manifest));
            if (catalog == null || catalog.Format != Format || catalog.Version != 1 || catalog.Files == null ||
                catalog.Folders == null || catalog.Missing == null || !Paths.Equals(catalog.PlannerHash, Hash(records)))
                throw new InvalidDataException("백업 형식 또는 일정 기록을 확인할 수 없습니다.");
            var planner = CloudJson.Read<PlannerDocument>(Utf8.GetString(records));
            PlannerStore.ValidateTransfer(planner);
            var entries = new Dictionary<string,ZipArchiveEntry>(StringComparer.Ordinal);
            foreach (var entry in zip.Entries)
            {
                if (entries.ContainsKey(entry.FullName)) throw new InvalidDataException("중복된 백업 항목입니다.");
                entries.Add(entry.FullName, entry);
            }
            var folders = new HashSet<string>(Paths);
            foreach (var dir in catalog.Folders) { CheckPath(dir); if (!folders.Add(dir)) throw new InvalidDataException("중복된 이력 폴더입니다."); }
            var files = new Dictionary<string,PortableFile>(Paths);
            foreach (var f in catalog.Files)
            {
                if (f == null) throw new InvalidDataException("누락된 백업 파일 항목입니다.");
                CheckPath(f.Path);
                ZipArchiveEntry content;
                if (f.Bytes < 0 || f.ModifiedUtcTicks.HasValue && (f.ModifiedUtcTicks < DateTime.FromFileTimeUtc(0).Ticks || f.ModifiedUtcTicks > DateTime.MaxValue.Ticks) ||
                    f.Hash == null || !System.Text.RegularExpressions.Regex.IsMatch(f.Hash, "^[A-Fa-f0-9]{64}$") ||
                    folders.Contains(f.Path) || files.ContainsKey(f.Path) || !entries.TryGetValue("files/" + f.Path, out content) || content.Length != f.Bytes)
                    throw new InvalidDataException("보관 파일 목록과 ZIP의 내용이 다릅니다.");
                files.Add(f.Path, f);
            }
            foreach (var item in folders.Concat(files.Keys))
            {
                var slash = item.LastIndexOf('/');
                if (slash >= 0 && !folders.Contains(item.Substring(0, slash))) throw new InvalidDataException("상위 이력 폴더가 누락되었습니다.");
            }
            if (entries.Count != files.Count + 2) throw new InvalidDataException("백업 목록에 없는 파일이 있습니다.");
            foreach (var evidence in Evidence(planner))
            {
                if (String.IsNullOrEmpty(evidence.ArchivedPath)) continue;
                PortableFile bound;
                if (!files.TryGetValue(evidence.ArchivedPath, out bound) || IsShortcut(bound.Path) || !Paths.Equals(evidence.Digest, bound.Hash))
                    throw new InvalidDataException("회의 자료와 고정된 판본이 일치하지 않습니다.");
            }
            return new PortableBackup(path, planner, catalog, Hash(manifest));
        }

        internal async Task<RestoreResult> RestoreAsync(PlannerStore store, FolderArchive archive)
        {
            await archive.PortableGate.WaitAsync();
            try
            {
                if (Catalog.Version == 0)
                {
                    var fresh = await Task.Run(() => Inspect(path));
                    if (fresh.fingerprint != fingerprint) throw new InvalidDataException("선택한 뒤 백업이 바뀌었습니다. 다시 선택하세요.");
                    var result = await Task.Run(() => { lock (archive.TransferLock) return RelinkLegacy(fresh.Planner,archive); });
                    result.Records = store.MergeTransfer(fresh.Planner, delegate {});
                    return result;
                }
                using (var stage = await Task.Run(() => Prepare(archive)))
                {
                    // Commit on the caller's dispatcher after all bytes and target paths have been verified.
                    stage.Result.Records = store.MergeTransfer(stage.Planner, stage.Accept);
                    return stage.Result;
                }
            }
            finally { archive.PortableGate.Release(); }
        }

        private RestoreStage Prepare(FolderArchive archive)
        {
            lock (archive.TransferLock)
            using (var input = File.OpenRead(path))
            using (var zip = new ZipArchive(input, ZipArchiveMode.Read))
            {
                var live = Read(path, zip);
                if (live.fingerprint != fingerprint) throw new InvalidDataException("선택한 뒤 백업이 바뀌었습니다. 다시 선택하세요.");
                var stage = new RestoreStage(archive.Root, live.Planner);
                try { stage.Place(zip, live.Catalog); return stage; }
                catch { stage.Dispose(); throw; }
            }
        }

        private sealed class RestoreStage : IDisposable
        {
            internal readonly PlannerDocument Planner;
            internal readonly RestoreResult Result = new RestoreResult();
            private readonly string root, staging;
            private readonly List<string> createdDirs = new List<string>();
            private readonly List<KeyValuePair<string,string>> createdFiles = new List<KeyValuePair<string,string>>();
            private bool accepted;

            internal RestoreStage(string destination, PlannerDocument planner)
            {
                Planner = planner;
                root = destination;
                Ensure(root);
                var pending = Path.Combine(root, FolderArchive.PendingFolder);
                var directory = Directory.CreateDirectory(pending);
                FolderArchive.CheckLink(directory);
                if ((directory.Attributes & FileAttributes.Hidden) == 0) directory.Attributes |= FileAttributes.Hidden;
                staging = Path.Combine(pending, Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
            }

            private void Ensure(string dir)
            {
                if (File.Exists(dir)) throw new IOException("같은 이름의 파일이 폴더 위치에 있습니다. " + Path.GetFileName(dir));
                if (!Directory.Exists(dir)) { Directory.CreateDirectory(dir); createdDirs.Add(dir); }
                FolderArchive.CheckLink(new DirectoryInfo(dir));
            }

            private string Target(string rel)
            {
                var result = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
                if (!FolderArchive.IsWithin(result, root) || Paths.Equals(result, root)) throw new InvalidDataException("이력 폴더 경계를 벗어났습니다.");
                return result;
            }

            internal void Place(ZipArchive zip, PortableCatalog catalog)
            {
                var targets = new Dictionary<string,string>(Paths);
                for (var i = 0; i < catalog.Files.Length; i++)
                {
                    var f = catalog.Files[i];
                    using (var input = zip.GetEntry("files/" + f.Path).Open())
                    using (var output = new FileStream(Path.Combine(staging, i.ToString(CultureInfo.InvariantCulture)), FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        if (!Paths.Equals(CopyVerified(input, output, f.Bytes), f.Hash)) throw new InvalidDataException("파일 검증 실패 · " + f.Path);
                    if (f.ModifiedUtcTicks.HasValue) File.SetLastWriteTimeUtc(Path.Combine(staging, i.ToString(CultureInfo.InvariantCulture)),
                        new DateTime(f.ModifiedUtcTicks.Value, DateTimeKind.Utc));
                }
                foreach (var dir in catalog.Folders.OrderBy(s => s.Length)) Ensure(Target(dir));
                for (var i = 0; i < catalog.Files.Length; i++)
                {
                    var f = catalog.Files[i];
                    var wanted = Target(f.Path);
                    var temp = Path.Combine(staging, i.ToString(CultureInfo.InvariantCulture));
                    var actual = PlaceFile(temp, wanted, f);
                    targets.Add(f.Path, actual);
                    if (!Paths.Equals(actual, wanted)) Result.Renamed++;
                }
                foreach (var e in Evidence(Planner))
                    if (!String.IsNullOrEmpty(e.ArchivedPath)) e.ArchivedPath = targets[e.ArchivedPath];
            }

            private string PlaceFile(string temp, string wanted, PortableFile file)
            {
                var ext = Path.GetExtension(wanted);
                var stem = Path.GetFileNameWithoutExtension(wanted);
                if (ext.Length > 40 || stem.Length == 0) { ext = ""; stem = Path.GetFileName(wanted); }
                for (var attempt = 0; ; attempt++)
                {
                    var suffix = " (복원-" + file.Hash.Substring(0,8) + (attempt < 2 ? "" : "-" + attempt) + ")";
                    var candidate = attempt == 0 ? wanted : Path.Combine(Path.GetDirectoryName(wanted),
                        stem.Substring(0, Math.Min(stem.Length, 255 - ext.Length - suffix.Length)) + suffix + ext);
                    if (Directory.Exists(candidate)) continue;
                    if (File.Exists(candidate))
                    {
                        var info = new FileInfo(candidate);
                        FolderArchive.CheckLink(info);
                        if (info.Length == file.Bytes && Paths.Equals(ProjectDesk.Digest(candidate), file.Hash)) { Result.Reused++; return candidate; }
                        continue;
                    }
                    try { File.Move(temp, candidate); }
                    catch (IOException) { if (File.Exists(candidate) || Directory.Exists(candidate)) { attempt--; continue; } throw; }
                    createdFiles.Add(new KeyValuePair<string,string>(candidate,file.Hash));
                    Result.Added++;
                    return candidate;
                }
            }

            internal void Accept() { accepted = true; }

            public void Dispose()
            {
                // This hidden directory only holds disposable verified copies; an antivirus file lock must not
                // turn an already committed restore into a reported failure or prevent rollback of published files.
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                if (accepted) return;
                foreach (var pair in createdFiles)
                    if (File.Exists(pair.Key) && Paths.Equals(ProjectDesk.Digest(pair.Key), pair.Value)) File.Delete(pair.Key);
                foreach (var dir in createdDirs.OrderByDescending(s => s.Length))
                    if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
        }
    }
}
