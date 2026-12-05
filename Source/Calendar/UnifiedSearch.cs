using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace CtrlDesk
{
    internal enum SearchSource { All, Calendar, ToDo, Archive }

    internal sealed class UnifiedHit
    {
        internal string Name;
        internal string Location;
        internal string Excerpt;
        internal CalendarEntry Event;
        internal TodoEntry Task;
        internal string FilePath;
        internal MeetingRecord Meeting;
        internal string Label { get { return Meeting != null ? "회의·회신" : FilePath != null ? "자료 이력" : Event == null ? "내 할 일" : Event.IsLocal ? "내 일정" : Event.Calendar; } }
    }

    internal sealed class UnifiedResult
    {
        internal UnifiedHit[] Hits;
        internal int Count;
    }

    internal static class UnifiedSearch
    {
        private const int VisibleLimit = 60;

        private sealed class SearchPeriod
        {
            internal DateTime First, Last;
        }

        private static readonly Regex KoreanDate = new Regex(
            @"(?<![\p{L}\p{N}-])(?<y>[0-9]{4})년\s*(?<m>[0-9]{1,2})월(?:\s*(?<d>[0-9]{1,2})일)?(?![\p{L}\p{N}-])");

        private static string[] Words(string query)
        {
            var canonical = KoreanDate.Replace(Fold(query), delegate(Match match) {
                var month = match.Groups["m"].Value.PadLeft(2, '0');
                var day = match.Groups["d"];
                var value = match.Groups["y"].Value + "-" + month + (day.Success ? "-" + day.Value.PadLeft(2, '0') : "");
                return Period(value) == null ? match.Value : value;
            });
            return canonical.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        }

        private static SearchPeriod Period(string term)
        {
            bool month = term.Length == 7;
            DateTime first;
            if (!DateTime.TryParseExact(month ? term + "-01" : term, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out first) || first.Year < 1900 || first.Year > 9998) return null;
            return new SearchPeriod { First = first, Last = month ? RecurringPlan.LastOfMonth(first) : first };
        }

        internal static CalendarEntry[] LocalEvents(PlannerStore planner, string query, DateTime visibleFirst, DateTime visibleLast)
        {
            var period = Words(query).Select(Period).Where(p => p != null).OrderBy(p => p.Last - p.First).FirstOrDefault();
            return period == null ? planner.SearchFrom(visibleFirst, visibleLast).ToArray() : planner.EventsBetween(period.First, period.Last);
        }

        internal static UnifiedResult Find(CalendarEntry[] events, TodoEntry[] tasks,
            SearchSource filter, string query, CancellationToken cancel, MeetingRecord[] meetings = null, string archiveRoot = null)
        {
            var terms = Words(query);
            if (terms.Length == 0)
                return new UnifiedResult { Hits = new UnifiedHit[0] };

            var eventHits = new List<UnifiedHit>();
            var todoHits = new List<UnifiedHit>();
            var count = 0;
            if (filter == SearchSource.All || filter == SearchSource.Calendar)
            {
                var periods = terms.Select(Period).Where(p => p != null).ToArray();
                var names = terms.Where(t => Period(t) == null).ToArray();
                foreach (var record in events)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!periods.All(p => record.WeekOnly && p.First == p.Last ? record.Start.Date == p.First :
                        record.InPeriod(p.First, p.Last))) continue;
                    if (!Matches(names, record.Title, record.Calendar, record.DateLabel, record.Description, record.Location,
                        record.CategoryLabel, WorkClassification.ActivityLabel(record.Activity)))
                        continue;
                    count++;
                    if (eventHits.Count < VisibleLimit)
                        eventHits.Add(new UnifiedHit { Event = record, Name = record.Title,
                            Location = Join(record.DateLabel, record.Category == WorkCategory.Meeting && record.Activity != DesignActivity.CustomerMeeting ? record.CategoryLabel : "",
                                WorkClassification.ActivityLabel(record.Activity)),
                            Excerpt = CloudText.Preview(Join(record.IsLocal ? "" : record.Calendar,
                                record.Location, record.Description)) });
                }
            }
            if (filter == SearchSource.All || filter == SearchSource.ToDo)
            {
                foreach (var record in tasks)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (!Matches(terms, record.Title, record.Description, record.DueLabel, record.Planned.HasValue ? PlannerStore.DayKey(record.Planned.Value) : null, record.StatusLabel, record.CategoryLabel,
                        WorkClassification.ActivityLabel(record.Activity)))
                        continue;
                    count++;
                    if (todoHits.Count < VisibleLimit)
                        todoHits.Add(new UnifiedHit { Task = record, Name = record.Title,
                            Location = Join(record.Category == WorkCategory.Task ? null : record.CategoryLabel,
                                WorkClassification.ActivityLabel(record.Activity), record.StatusLabel, record.DueLabel),
                            Excerpt = CloudText.Preview(record.Description) });
                }
            }
            var resources = new List<UnifiedHit>();
            if (filter == SearchSource.All || filter == SearchSource.Archive)
            {
                foreach (var m in meetings ?? new MeetingRecord[0])
                {
                    cancel.ThrowIfCancellationRequested();
                    var refs=String.Join(" ",(m.Files??new MeetingEvidence[0]).Select(f=>Join(f.FileName,f.Revision,f.Location)));
                    var state = MeetingReview.Status(m);
                    var history = MeetingReview.History(m).Reverse().Select(h => Join(MeetingReview.Label(h.Kind), MeetingReview.LocalStamp(h), MeetingReview.ReceiptLabel(h.ReceivedAt), h.Text, h.Owner, h.CheckDay, MeetingReview.EvidenceLabel(h.Evidence))).ToArray();
                    if (!Matches(terms, m.Title, m.Project, m.Day, m.CheckDay, m.Owner, m.Agenda, m.Decisions, m.NextActions, m.Question, m.Answer, m.DrawingValue, m.SheetValue, refs, state, String.Join(" ", history))) continue;
                    count++;
                    if (resources.Count < VisibleLimit)
                    {
                        var followUp = String.IsNullOrWhiteSpace(m.CheckDay) ? null : "회신 확인 " + m.CheckDay;
                        var minutes = new[] { m.Agenda, m.Decisions, m.NextActions }.Where(v => !String.IsNullOrEmpty(v))
                            .SelectMany(v => v.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
                        var matched = history.Concat(minutes).Select(h => new { Text = h, Normalized = Fold(h) })
                            .Select(h => new { h.Text, Score = terms.Count(t => h.Normalized.Contains(t)) })
                            .Where(h => h.Score > 0).OrderByDescending(h => h.Score).Select(h => h.Text).FirstOrDefault();
                        resources.Add(new UnifiedHit { Meeting = m, Name = m.Title, Location = Join(m.Project, m.Day),
                            Excerpt = CloudText.Preview(Join(state, followUp, matched, m.Question, m.Answer, refs)) });
                    }
                }
                foreach(var hit in FindFiles(archiveRoot,terms,cancel)) {count++;if(resources.Count<VisibleLimit)resources.Add(hit);}
            }
            var groups = new[] { eventHits, todoHits, resources };
            var visible = new List<UnifiedHit>();
            for (var index = 0; index < groups.Max(group => group.Count) && visible.Count < VisibleLimit; index++)
                foreach (var group in groups)
                    if (index < group.Count && visible.Count < VisibleLimit)
                        visible.Add(group[index]);
            return new UnifiedResult { Hits = visible.ToArray(), Count = count };
        }

        private static IEnumerable<UnifiedHit> FindFiles(string root, string[] terms, CancellationToken cancel)
        {
            if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) yield break;
            var folders=new Stack<string>();
            folders.Push(root);
            while(folders.Count>0)
            {
                cancel.ThrowIfCancellationRequested();
                var folder=folders.Pop();
                string[] children;
                try {children=Directory.GetFileSystemEntries(folder);}
                catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                foreach(var p in children)
                {
                    cancel.ThrowIfCancellationRequested();
                    var name=Path.GetFileName(p);
                    if(name==".pending")continue;
                    string excerpt=null;
                    string relativeFolder;
                    bool match;
                    try
                    {
                        var attr=File.GetAttributes(p);
                        if((attr&FileAttributes.ReparsePoint)!=0) continue;
                        var isDir=(attr&FileAttributes.Directory)!=0;
                        if(isDir)folders.Push(p);
                        var relative=p.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length).TrimStart(Path.DirectorySeparatorChar);
                        relativeFolder = (Path.GetDirectoryName(relative) ?? "").Replace(Path.DirectorySeparatorChar.ToString(), " › ");
                        match=Matches(terms,relative);
                        var ext=Path.GetExtension(name).ToLowerInvariant();
                        if(!match && !isDir && (ext==".md"||ext==".txt"))
                        {
                            using(var stream=new FileStream(p,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                            using(var reader=new StreamReader(stream,Encoding.UTF8,true))
                            {
                                var buffer=new char[64*1024];
                                var length=reader.ReadBlock(buffer,0,buffer.Length);
                                var content=new string(buffer,0,length);
                                match=Matches(terms,relative,content);
                                if(match)excerpt=content.Split('\n').FirstOrDefault(l=>terms.Any(t=>Fold(l).Contains(t)));
                            }
                        }
                    }
                    catch(IOException){continue;}catch(UnauthorizedAccessException){continue;}
                    if(match)yield return new UnifiedHit{FilePath=p,Name=name,Location=relativeFolder,Excerpt=CloudText.Preview(excerpt)};
                }
            }
        }

        private static bool Matches(string[] terms, params string[] fields)
        {
            var text = Fold(String.Join("\n", fields));
            return terms.All(term => text.IndexOf(term, StringComparison.Ordinal) >= 0);
        }

        private static string Fold(string text)
        {
            return (text ?? "").Normalize(NormalizationForm.FormKC).ToUpperInvariant()
                .Replace('\u2010', '-').Replace('\u2011', '-').Replace('\u2012', '-')
                .Replace('\u2013', '-').Replace('\u2014', '-').Replace('\u2212', '-');
        }

        internal static string Join(params string[] parts)
        {
            return String.Join(" · ", parts.Where(part => !String.IsNullOrWhiteSpace(part)));
        }
    }
}
