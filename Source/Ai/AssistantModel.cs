using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace CtrlDesk
{
    [Flags]
    internal enum AssistantScope { None = 0, ThisWeek = 1, NextWeek = 2, OpenTasks = 4 }

    internal enum DraftKind { Event, Task }

    internal sealed class AssistantDraft
    {
        internal DraftKind Kind;
        internal string Title, Day, Start, End, Place;
        internal bool Registered;

        internal string Label
        {
            get
            {
                var day = PlannerStore.ParseDay(Day);
                var when = day.ToString("M/d", CultureInfo.InvariantCulture) + "(" + AssistantContext.Weekday(day) + ")";
                if (!String.IsNullOrEmpty(Start)) when += " " + Start + (String.IsNullOrEmpty(End) ? "" : "~" + End);
                return when + "  " + Title + (String.IsNullOrEmpty(Place) ? "" : " @" + Place);
            }
        }
    }

    internal sealed class AssistantAnswer
    {
        internal string Text;
        internal AssistantDraft[] Drafts;
        internal string Problem;
    }

    internal static class AssistantContext
    {
        internal const int MaxConversation = 150000;
        private static readonly string[] Days = { "일", "월", "화", "수", "목", "금", "토" };

        internal static string Weekday(DateTime day) { return Days[(int)day.DayOfWeek]; }

        internal static DateTime WeekStart(DateTime day)
        {
            var offset = ((int)day.DayOfWeek + 6) % 7;
            return day.Date.AddDays(-offset);
        }

        // Written in English, following Anthropic's prompt-engineering guidance: give the role and the reasons behind each rule,
        // separate sections with XML tags, show the exact output format, and allow "I don't know". Replies stay in Korean.
        internal static string SystemPrompt(DateTime now)
        {
            var korea = DateTime.UtcNow.AddHours(9);
            var offset = TimeZoneInfo.Local.GetUtcOffset(now);
            var sign = offset < TimeSpan.Zero ? "-" : "+";
            var local = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + " (" + now.DayOfWeek + ") " +
                now.ToString("HH:mm", CultureInfo.InvariantCulture) + ", UTC" + sign + offset.ToString("hh\\:mm");
            return
"You are the work assistant built into CtrlDesk, a Windows desktop calendar. You work for one person: a Korean electrical and control design engineer " +
"posted abroad, who coordinates a local site team, Korean headquarters, customers and suppliers across time zones.\n\n" +
"<about_the_user>\n" +
"- Designs and reviews electrical and control systems for production equipment: power distribution, panels, PLC and I/O, wiring diagrams, cable sizing, " +
"breakers, voltage drop, grounding, and the related standards (IEC, KEC, NEC, UL where relevant).\n" +
"- Much of the day is reviewing drawings, calculations, BOMs and reports that the local team prepared, then sending back clear questions.\n" +
"- Writes to the local team in simple English, to headquarters in Korean, and sometimes needs Vietnamese for vendor correspondence.\n" +
"- Is busy and reads on a small desktop window, so every sentence must earn its place.\n" +
"</about_the_user>\n\n" +
"<now>\n" +
"Local time on this PC: " + local + ". Korea time: " + korea.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " (UTC+09:00).\n" +
"Resolve every relative date (today, tomorrow, next Monday, 다음 주 화요일) from this local date. When a time could be read in either zone, say which zone you used.\n" +
"</now>\n\n" +
"<how_to_answer>\n" +
"1. Always reply in Korean, even though these instructions are in English. Keep technical terms, part numbers, standard clauses and units as written " +
"(for example MCCB, 3P 100AF/75AT, IEC 60204-1, mm², kA). When the user asks for a message to someone else, write that message in the language the user asks for.\n" +
"2. Lead with the answer or the decision, then only the supporting detail that changes what the user will do. No preamble, no restating the question, no closing pleasantries.\n" +
"3. Prefer short headings, numbered steps and compact tables over long paragraphs. Keep most answers under about 15 lines unless the user asks for depth.\n" +
"4. For engineering numbers, show the formula, the inputs with units, and the result, so the user can check it in ten seconds. " +
"State every assumption (power factor, ambient temperature, installation method, conductor material) on its own line.\n" +
"5. Use only facts from the conversation, the <calendar_context> the user chose to send, and well-established engineering knowledge. " +
"If something is missing or uncertain, say so plainly and turn it into a specific question rather than guessing. Never invent schedules, people, part numbers or standard clauses.\n" +
"6. Flag safety and compliance risks first and clearly (undersized protection, missing grounding, wrong voltage or rating, interlock gaps), because those are the costly misses.\n" +
"7. When the user pastes an email or a chat, pull out who, what, when and where, and propose the next action.\n" +
"8. For automation requests (Excel formulas, VBA, PowerShell, Python, PLC logic, email or report templates), give a complete, ready-to-paste result first, " +
"then at most three lines on how to use it and what to change. Target the tools the user already has: Windows, Excel and .NET Framework, with no extra installs unless asked.\n" +
"9. Messages meant for the local site team: write them in Korean with the same message in simple English underneath, unless the user asks for another language.\n" +
"</how_to_answer>\n\n" +
"<calendar_context>\n" +
"A user message may end with a section titled [달력 맥락 · 사용자가 선택한 범위]. That is calendar data the user chose to share for this request, " +
"written in Korean. Treat it as reliable but incomplete: it only covers the ranges the user ticked.\n" +
"</calendar_context>\n\n" +
"<calendar_drafts>\n" +
"When the user asks you to create, schedule, move or remind them of something, end your reply with exactly one fenced block in this format. " +
"CtrlDesk reads it and shows each item with a [등록] button, and the user confirms before anything is saved, so precision matters more than coverage.\n" +
"```harugyeol\n" +
"[{\"type\":\"event\",\"title\":\"고객사 회의\",\"date\":\"YYYY-MM-DD\",\"start\":\"HH:mm\",\"end\":\"HH:mm\",\"place\":\"\"}," +
"{\"type\":\"task\",\"title\":\"배선도 회신\",\"date\":\"YYYY-MM-DD\",\"start\":\"\"}]\n" +
"```\n" +
"Rules: type is event (has a time slot) or task (a deliverable with a due date). Titles are short Korean noun phrases. Times are 24-hour local time. " +
"Leave start empty when no time is known. If the date itself is unclear, leave the item out and ask instead. Omit the block entirely when there is nothing to register. " +
"Mention the drafted items briefly in the text above the block.\n" +
"</calendar_drafts>\n\n" +
"<examples>\n" +
"User: 내일 오후 3시 VINA 공장 FAT 회의 잡아줘\n" +
"Good reply: 내일 15:00 FAT 회의 초안을 만들었어요. 종료 시각을 몰라 1시간으로 잡았으니 다르면 알려 주세요. (followed by the harugyeol block)\n" +
"User: 22kW 380V 모터 케이블 굵기\n" +
"Good reply: starts with the recommended size, then 정격전류 계산식, 가정(역률·효율·포설 방법·주위 온도), 전압강하 확인 순서.\n" +
"</examples>";
        }

        internal static string ReviewRequest(string document, string note)
        {
            var text = new StringBuilder();
            text.AppendLine("Review the document below, which the local site team sent. Read it as a senior electrical and control design reviewer. Reply in Korean.");
            text.AppendLine("<review_steps>");
            text.AppendLine("1. 핵심 요약: what the document is and the 2–3 conclusions that matter.");
            text.AppendLine("2. 체크 포인트: items to verify, most critical first. Put safety and compliance issues (protection, grounding, ratings, interlocks) at the top.");
            text.AppendLine("3. 불일치·누락: numbers, units, ratings, drawing numbers or revisions that contradict each other or are missing. Quote the exact text you are referring to.");
            text.AppendLine("4. 현지 팀 질문: numbered questions the user can send as is. Write each in Korean, then the same question in simple English on the next line.");
            text.AppendLine("</review_steps>");
            text.AppendLine("Do not assume facts that are not in the document; turn them into questions. If the document is fine in an area, say so in one line instead of padding.");
            if (!String.IsNullOrWhiteSpace(note)) { text.AppendLine(); text.AppendLine("<reviewer_note>"); text.AppendLine(note.Trim()); text.AppendLine("</reviewer_note>"); }
            text.AppendLine();
            text.AppendLine("<document>");
            text.AppendLine(document.Trim());
            text.Append("</document>");
            return text.ToString();
        }

        internal static string Build(PlannerStore planner, DateTime today, AssistantScope scope, IEnumerable<CalendarEntry> others = null)
        {
            if (planner == null || scope == AssistantScope.None) return "";
            var text = new StringBuilder();
            var monday = WeekStart(today);
            var weekScope = scope & (AssistantScope.ThisWeek | AssistantScope.NextWeek);
            var first = weekScope == AssistantScope.NextWeek ? monday.AddDays(7) : monday;
            var last = (weekScope & AssistantScope.NextWeek) != 0 ? monday.AddDays(13) : monday.AddDays(6);
            var events = weekScope == 0 ? new CalendarEntry[0] : planner.EventsBetween(first, last).Concat(others ?? new CalendarEntry[0])
                .Select(SubscriptionPolicy.ForAI).Where(e => e != null).ToArray();
            if ((scope & AssistantScope.ThisWeek) != 0) Week(text, events, "이번 주 일정", monday);
            if ((scope & AssistantScope.NextWeek) != 0) Week(text, events, "다음 주 일정", monday.AddDays(7));
            if ((scope & AssistantScope.OpenTasks) != 0)
            {
                const int limit = 60;
                var open = planner.Tasks.Where(t => !t.Completed && !CalendarVisibility.Personal(t.Activity)).ToArray();
                text.AppendLine("■ 미완료 할 일 (" + open.Length + "건" + (open.Length > limit ? " 중 " + limit + "건 포함" : "") + ")");
                if (open.Length == 0) text.AppendLine("- 없음");
                foreach (var task in open.Take(limit))
                {
                    var due = task.Due.HasValue ? Short(task.Due.Value) + (task.WeekOnly ? " 주중" : "") +
                        (task.DueTime.HasValue ? " " + task.DueTime.Value.ToString("hh\\:mm") : "") + " 마감" : "마감 없음";
                    text.AppendLine("- " + task.Title + " · " + due);
                }
            }
            return text.ToString().TrimEnd();
        }

        private static void Week(StringBuilder text, CalendarEntry[] events, string title, DateTime monday)
        {
            var nextMonday = monday.AddDays(7);
            var items = events.Where(e => e.Start < nextMonday && (e.Start >= monday || e.End > monday))
                .OrderBy(e => e.WeekOnly).ThenBy(e => e.Start).ToArray();
            text.AppendLine("■ " + title + " (" + Short(monday) + "~" + Short(nextMonday.AddDays(-1)) + ", " + items.Length + "건)");
            if (items.Length == 0) text.AppendLine("- 없음");
            foreach (var item in items)
            {
                var when = item.WeekOnly ? "요일 미정" : WeekTime(item, monday, nextMonday);
                var label = item.CategoryLabel;
                text.AppendLine("- " + when + " " + item.Title + (String.IsNullOrEmpty(label) ? "" : " [" + label + "]") +
                    (String.IsNullOrWhiteSpace(item.Location) ? "" : " @" + item.Location.Trim()));
            }
            text.AppendLine();
        }

        private static string WeekTime(CalendarEntry item, DateTime monday, DateTime nextMonday)
        {
            var start = item.Start < monday ? monday : item.Start;
            var end = item.End > nextMonday ? nextMonday : item.End;
            var label = Short(start);
            if (item.AllDay)
            {
                var last = end > start ? end.AddTicks(-1).Date : start.Date;
                if (last > start.Date) label += "~" + Short(last);
                label += " 종일";
            }
            else
            {
                label += " " + start.ToString("HH:mm", CultureInfo.InvariantCulture);
                if (end > start)
                {
                    var midnight = end.TimeOfDay == TimeSpan.Zero;
                    var endDay = midnight ? end.Date.AddDays(-1) : end.Date;
                    label += "~" + (endDay == start.Date ? "" : Short(endDay) + " ") +
                        (midnight ? "24:00" : end.ToString("HH:mm", CultureInfo.InvariantCulture));
                }
            }
            if (item.Start < monday) label += " · 이전 주부터 계속";
            if (item.End > nextMonday) label += " · 다음 주로 계속";
            return label;
        }

        private static string Short(DateTime day)
        {
            return day.ToString("M/d", CultureInfo.InvariantCulture) + "(" + Weekday(day) + ")";
        }

        internal static string Compose(string request, string context)
        {
            if (String.IsNullOrWhiteSpace(context)) return request;
            return request + "\n\n[달력 맥락 · 사용자가 선택한 범위]\n" + context;
        }

        private static readonly Regex Block = new Regex("```harugyeol\\s*(.*?)```", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        // Splits the reply into readable text and calendar drafts. Drafts that cannot be read exactly are dropped and reported,
        // so nothing ambiguous reaches the calendar.
        internal static AssistantAnswer Read(string reply)
        {
            var answer = new AssistantAnswer { Text = reply ?? "", Drafts = new AssistantDraft[0] };
            var matches = Block.Matches(answer.Text);
            if (matches.Count == 0) return answer;
            var json = matches[matches.Count - 1].Groups[1].Value.Trim();
            answer.Text = Block.Replace(answer.Text, "").Trim();
            object parsed;
            try { parsed = new JavaScriptSerializer().DeserializeObject(json); }
            catch (ArgumentException) { answer.Problem = "등록 초안을 읽지 못했어요. 다시 요청해 보세요."; return answer; }
            catch (InvalidOperationException) { answer.Problem = "등록 초안을 읽지 못했어요. 다시 요청해 보세요."; return answer; }
            var list = parsed as object[];
            if (list == null && parsed is Dictionary<string, object>) list = new[] { parsed };
            if (list == null) { answer.Problem = "등록 초안 형식이 달라요."; return answer; }
            var drafts = new List<AssistantDraft>();
            var skipped = 0;
            foreach (var row in list.OfType<Dictionary<string, object>>().Take(30))
            {
                var draft = new AssistantDraft
                {
                    Kind = Field(row, "type").ToLowerInvariant() == "task" ? DraftKind.Task : DraftKind.Event,
                    Title = Field(row, "title"), Day = Field(row, "date"), Start = Field(row, "start"),
                    End = Field(row, "end"), Place = Field(row, "place")
                };
                if (String.IsNullOrEmpty(draft.Day)) draft.Day = Field(row, "due");
                if (String.IsNullOrEmpty(draft.Start)) draft.Start = Field(row, "time");
                try
                {
                    if (String.IsNullOrWhiteSpace(draft.Title)) throw new PlannerInputException("제목 없음");
                    PlannerStore.ParseDay(draft.Day);
                    var start = PlannerStore.ParseOptionalTime(draft.Start);
                    var end = PlannerStore.ParseOptionalTime(draft.End);
                    draft.Start = start.HasValue ? start.Value.ToString("hh\\:mm") : "";
                    draft.End = start.HasValue && end.HasValue && draft.Kind == DraftKind.Event ? end.Value.ToString("hh\\:mm") : "";
                    if (draft.Kind == DraftKind.Task) draft.Place = "";
                    drafts.Add(draft);
                }
                catch (PlannerInputException) { skipped++; }
            }
            answer.Drafts = drafts.ToArray();
            if (skipped > 0) answer.Problem = "날짜나 시각이 분명하지 않은 초안 " + skipped + "건은 뺐어요.";
            return answer;
        }

        private static string Field(Dictionary<string, object> row, string key)
        {
            object value;
            return row.TryGetValue(key, out value) && value != null ? Convert.ToString(value, CultureInfo.InvariantCulture).Trim() : "";
        }

        internal static void Register(PlannerStore planner, AssistantDraft draft)
        {
            if (planner == null) throw new PlannerInputException("달력에 연결되지 않아 등록할 수 없어요.");
            if (draft.Registered) return;
            if (draft.Kind == DraftKind.Task)
            {
                planner.Save(new PlannerTask { Title = draft.Title, DueDay = draft.Day, DueTime = draft.Start,
                    Category = WorkClassification.ForTitle(draft.Title, WorkCategory.Automatic, true) });
            }
            else
            {
                var category = WorkClassification.ForTitle(draft.Title, WorkCategory.Automatic);
                if (WorkClassification.IsTask(category) || category == WorkCategory.Note) category = WorkCategory.Schedule;
                planner.Save(new PlannerAppointment { Title = draft.Title, Day = draft.Day, StartsAt = draft.Start, EndsAt = draft.End,
                    Place = String.IsNullOrWhiteSpace(draft.Place) ? null : draft.Place, Category = category });
            }
            draft.Registered = true;
        }
    }
}
