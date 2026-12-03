using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace WorkCalendar
{
    internal sealed class DrawingDifferentException : IOException
    {
        internal DrawingDifferentException() : base("회의 당시 판본과 내용이 다릅니다.") { }
    }

    internal sealed class DrawingMatches
    {
        internal readonly List<string> Paths = new List<string>();
        internal int Different;
        internal int Unreadable;
    }

    internal static class DrawingFiles
    {
        private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;
        internal static bool HasDigest(MeetingEvidence file)
        { return file != null && Regex.IsMatch(file.Digest ?? "", @"\A[0-9A-Fa-f]{64}\z"); }

        internal static string OriginalName(string path)
        {
            if (String.IsNullOrEmpty(path)) return "";
            var stem = Regex.Replace(Path.GetFileNameWithoutExtension(path), @" \((?:\d+|복원-[0-9A-Fa-f]{8}(?:-\d+)?)\)$", "");
            return stem + Path.GetExtension(path);
        }

        private static bool Shortcut(string name)
        {
            return Names.Equals(Path.GetExtension(name), ".lnk") || Names.Equals(Path.GetExtension(name), ".url");
        }

        internal static bool RelatedName(string name, MeetingEvidence reference)
        {
            var archived = Path.GetFileName(reference.ArchivedPath);
            return Names.Equals(name, reference.FileName) || Names.Equals(name, archived) ||
                Names.Equals(OriginalName(name), OriginalName(reference.FileName)) ||
                (!String.IsNullOrEmpty(archived) && Names.Equals(OriginalName(name), OriginalName(archived)));
        }

        internal static FileStream OpenVerified(MeetingEvidence evidence, string path, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (!HasDigest(evidence)) throw new PlannerInputException("이전 기록에 판본을 비교할 정보가 없습니다. 확인한 파일을 회의에 새로 고정하세요.");
            if (String.IsNullOrWhiteSpace(path)) throw new FileNotFoundException();
            if ((Shortcut(path) && !Names.Equals(path,evidence.ArchivedPath)) || !Names.Equals(Path.GetExtension(path),Path.GetExtension(evidence.FileName)))
                throw new DrawingDifferentException();
            var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.SequentialScan);
            try
            {
                FolderArchive.CheckLink(new FileInfo(path));
                using (var checksum = SHA256.Create())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = file.Read(buffer, 0, buffer.Length)) != 0)
                    {
                        cancel.ThrowIfCancellationRequested();
                        checksum.TransformBlock(buffer, 0, read, buffer, 0);
                    }
                    checksum.TransformFinalBlock(buffer, 0, 0);
                    if (!Names.Equals(BitConverter.ToString(checksum.Hash).Replace("-", ""), evidence.Digest))
                        throw new DrawingDifferentException();
                }
                cancel.ThrowIfCancellationRequested();
                file.Position = 0;
                return file;
            }
            catch { file.Dispose(); throw; }
        }

        internal static bool ReadFailure(Exception e)
        {
            return e is IOException || e is UnauthorizedAccessException || e is Win32Exception ||
                e is System.Security.SecurityException || e is ArgumentException || e is NotSupportedException;
        }

        internal static DrawingMatches Search(string folder, MeetingEvidence pin, CancellationToken cancel)
        {
            if (!HasDigest(pin)) throw new PlannerInputException("이전 기록에 판본을 비교할 정보가 없습니다.");
            var result = new DrawingMatches();
            var stack = new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(Path.GetFullPath(folder)));
            while (stack.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                var dir = stack.Pop();
                try
                {
                    FolderArchive.CheckLink(dir);
                    foreach (var entry in dir.EnumerateFileSystemInfos())
                    {
                        cancel.ThrowIfCancellationRequested();
                        var sub = entry as DirectoryInfo;
                        if (sub != null)
                        {
                            if (!Names.Equals(sub.Name, FolderArchive.PendingFolder)) stack.Push(sub);
                            continue;
                        }
                        if (!RelatedName(entry.Name, pin) || Shortcut(entry.Name)) continue;
                        try
                        {
                            using (OpenVerified(pin, entry.FullName, cancel)) result.Paths.Add(entry.FullName);
                        }
                        catch (DrawingDifferentException) { result.Different++; }
                        catch (Exception e) { if (!ReadFailure(e)) throw; result.Unreadable++; }
                    }
                }
                catch (Exception e) { if (!ReadFailure(e)) throw; result.Unreadable++; }
            }
            result.Paths.Sort(Names);
            return result;
        }

        internal static async Task<MeetingEvidence> Connect(PlannerStore store, FolderArchive archive, string meetingId,
            MeetingEvidence expected, string candidate, CancellationToken cancel)
        {
            var full = Path.GetFullPath(candidate);
            await archive.PortableGate.WaitAsync(cancel);
            string placed = null;
            bool created = false;
            try
            {
                var meeting = store.Meetings.FirstOrDefault(m => m.EventId == meetingId);
                if (meeting == null) throw new PlannerInputException("회의가 변경되었습니다. 다시 열어 주세요.");
                var day = PlannerStore.ParseDay(meeting.Day);
                using (await Task.Run(() => OpenVerified(expected, full, cancel), cancel))
                {
                    placed = await Task.Run(() => archive.KeepDrawing(day, full, expected, cancel, out created), cancel);
                    // Keep the managed file read-locked through the planner commit. The source may be on another disk.
                    using (var managed = Names.Equals(placed, full) ? null :
                        await Task.Run(() => OpenVerified(expected, placed, cancel), cancel))
                    {
                        cancel.ThrowIfCancellationRequested();
                        var result = store.RelinkDrawing(meetingId, expected, placed);
                        var added = created;
                        created = false;
                        if (added) archive.NotifyStoredFile();
                        return result;
                    }
                }
            }
            finally
            {
                try
                {
                    if (created && placed != null && !store.Meetings.Any(m => (m.Files ?? new MeetingEvidence[0]).Any(f => Names.Equals(f.ArchivedPath,placed))) &&
                        Names.Equals(ProjectDesk.Digest(placed), expected.Digest)) File.Delete(placed);
                }
                catch (Exception e) { if (!ReadFailure(e)) throw; }
                finally { archive.PortableGate.Release(); }
            }
        }
    }

    internal sealed partial class PlannerStore
    {
        internal MeetingEvidence RelinkDrawing(string id, MeetingEvidence expected, string path)
        {
            var meeting = Meetings.FirstOrDefault(m => m.EventId == id);
            var current = meeting == null ? null : MeetingReview.Match(meeting, expected);
            if (current == null) throw new PlannerInputException("회의의 고정 판본이 변경되었습니다. 다시 열어 주세요.");
            if (String.Equals(current.ArchivedPath, path, StringComparison.OrdinalIgnoreCase)) return current;
            if (!String.Equals(current.ArchivedPath, expected.ArchivedPath, StringComparison.OrdinalIgnoreCase))
                throw new PlannerInputException("다른 창에서 도면 위치를 변경했습니다. 회의를 다시 열어 주세요.");
            var linked = current.WithPath(path);
            var updated = meeting.Copy();
            updated.Files = meeting.Files.Select(f => Object.ReferenceEquals(f,current) ? linked : f).ToArray();
            Commit(new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                Meetings = Meetings.Select(m => m == meeting ? updated : m).ToArray() });
            return linked;
        }
    }
}
