using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace CtrlDesk
{
    internal sealed partial class PlannerStore
    {
        internal PlannerDocument TransferSnapshot()
        {
            if (Problem != null) throw new PlannerInputException(Problem);
            var current = new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                Meetings = Meetings, Colors = document.Colors };
            return CloudJson.Read<PlannerDocument>(CloudJson.Write(current));
        }

        internal bool IsPlannerFile(string candidate)
        {
            return String.Equals(Path.GetFullPath(path), Path.GetFullPath(candidate), StringComparison.OrdinalIgnoreCase);
        }

        internal static void ValidateTransfer(PlannerDocument incoming)
        {
            if (incoming == null || incoming.Appointments == null || incoming.Tasks == null)
                throw new InvalidDataException("일정이나 할 일 목록을 읽을 수 없습니다.");
            CheckIds(incoming.Appointments.Select(a => a == null ? null : a.Id));
            CheckIds(incoming.Tasks.Select(t => t == null ? null : t.Id));
            CheckIds((incoming.Meetings ?? new MeetingRecord[0]).Select(m => m == null ? null : m.EventId));
            foreach (var a in incoming.Appointments)
            {
                RequiredTitle(a.Title);
                // Validate the same expanded occurrences the calendar will publish, before writing any files.
                Expand(a, DateTime.Today).ToArray();
            }
            foreach (var t in incoming.Tasks)
            {
                RequiredTitle(t.Title);
                t.ToEntry();
            }
            foreach (var m in incoming.Meetings ?? new MeetingRecord[0])
            {
                MeetingReview.Validate(m);
                if (!String.IsNullOrWhiteSpace(m.Day)) ParseDay(m.Day);
                if (!String.IsNullOrEmpty(m.CheckDay)) ParseDay(m.CheckDay);
                if ((m.Files ?? new MeetingEvidence[0]).Any(f => f == null || String.IsNullOrWhiteSpace(f.FileName) ||
                    f.PdfPage.HasValue && f.PdfPage.Value < 1))
                    throw new InvalidDataException("회의 자료의 이름 또는 PDF 쪽 번호를 확인하세요.");
            }
        }

        private static void CheckIds(IEnumerable<string> ids)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in ids)
                if (String.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    throw new InvalidDataException("백업에 비어 있거나 중복된 기록 ID가 있습니다.");
        }

        internal int MergeTransfer(PlannerDocument incoming, Action persisted)
        {
            if (Problem != null) throw new PlannerInputException(Problem);
            ValidateTransfer(incoming);
            var appointments = new HashSet<string>(document.Appointments.Select(a => a.Id));
            var tasks = new HashSet<string>(document.Tasks.Select(t => t.Id));
            var newAppointments = incoming.Appointments.Where(a => appointments.Add(a.Id)).ToArray();
            var newTasks = incoming.Tasks.Where(t => tasks.Add(t.Id)).ToArray();
            var changed = newAppointments.Length + newTasks.Length;
            var meetings = Meetings.ToList();
            var positions = meetings.Select((m, i) => new { m.EventId, Index = i }).ToDictionary(x => x.EventId, x => x.Index);
            foreach (var m in incoming.Meetings ?? new MeetingRecord[0])
            {
                int at;
                if (!positions.TryGetValue(m.EventId, out at)) { meetings.Add(m); changed++; continue; }
                var current = meetings[at];
                var files = (current.Files ?? new MeetingEvidence[0]).ToList();
                var updated = false;
                foreach (var file in m.Files ?? new MeetingEvidence[0])
                {
                    var existing = files.FindIndex(f => f.SameReference(file));
                    if (existing < 0) { files.Add(file); updated = true; }
                    else if (!String.IsNullOrEmpty(file.ArchivedPath) &&
                        !String.Equals(files[existing].ArchivedPath, file.ArchivedPath, StringComparison.OrdinalIgnoreCase))
                    { files[existing] = file; updated = true; }
                }
                var actions = (current.ActionIds ?? new string[0]).Union(m.ActionIds ?? new string[0]).ToArray();
                var history = MeetingReview.History(current);
                var known = new HashSet<string>(history.Select(h => h.Id), StringComparer.Ordinal);
                var additional = MeetingReview.History(m).Where(h => known.Add(h.Id)).ToArray();
                var merged = current.Copy();
                if (String.IsNullOrEmpty(merged.Agenda) && !String.IsNullOrEmpty(m.Agenda)) { merged.Agenda = m.Agenda; updated = true; }
                if (String.IsNullOrEmpty(merged.Decisions) && !String.IsNullOrEmpty(m.Decisions)) { merged.Decisions = m.Decisions; updated = true; }
                if (String.IsNullOrEmpty(merged.NextActions) && !String.IsNullOrEmpty(m.NextActions)) { merged.NextActions = m.NextActions; updated = true; }
                if (!updated && additional.Length == 0 && actions.Length == (current.ActionIds ?? new string[0]).Length) continue;
                merged.Files = files.ToArray();
                merged.ActionIds = actions;
                if (additional.Length > 0)
                    merged.ReviewHistory = history.Concat(additional).OrderBy(h => h.RecordedUtc, StringComparer.Ordinal).ToArray();
                meetings[at] = merged;
                changed++;
            }
            var colors = new Dictionary<string,string>(document.Colors ?? new Dictionary<string,string>());
            foreach (var pair in incoming.Colors ?? new Dictionary<string,string>())
                if (!colors.ContainsKey(pair.Key) && Ui.EntryColor(pair.Value) != null) colors.Add(pair.Key, pair.Value);
            if (changed == 0 && colors.Count == (document.Colors == null ? 0 : document.Colors.Count)) { persisted(); return 0; }
            Commit(new PlannerDocument { Appointments = document.Appointments.Concat(newAppointments).ToArray(),
                Tasks = document.Tasks.Concat(newTasks).ToArray(), Meetings = meetings.ToArray(), Colors = colors }, persisted);
            return changed;
        }
    }
}
