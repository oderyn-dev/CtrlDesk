using System;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace WorkCalendar
{
    public enum WorkCategory { Automatic, Schedule, Meeting, Task, NextWeekTask, Note }
    [TypeConverter(typeof(DesignActivityConverter))]
    public enum DesignActivity { Automatic, CustomerMeeting, Drawing, General = 4, Approval, Purchase, PanelBuild, Commission, Family, Social }

    // A few imported backups use the old enum name instead of its numeric value.
    internal sealed class DesignActivityConverter : EnumConverter
    {
        public DesignActivityConverter() : base(typeof(DesignActivity)) { }
        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            if (String.Equals(value as string, "SiteCrew", StringComparison.OrdinalIgnoreCase)) return DesignActivity.General;
            return base.ConvertFrom(context, culture, value);
        }
    }

    internal sealed class WorkLine
    {
        internal string Title;
        internal string Time;
        internal WorkCategory ExplicitCategory;
    }

    internal static class WorkClassification
    {
        private const RegexOptions MatchOptions = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        private const string NextWeekWords = @"(?:차주|다음\s*주|내주)";
        private static readonly Regex Prefix = new Regex(
            @"^(?<label>" + NextWeekWords + @"(?:\s*할\s*일)?|할\s*일|to[\s-]*do|회의|미팅|meeting|일정|메모)\s*[:：]\s*", MatchOptions);
        private static readonly Regex NextWeek = new Regex(
            @"(?<![\p{L}\p{N}])" + NextWeekWords + @"(?=$|[^\p{L}\p{N}]|에(?=\s|$)|부터|까지|에는|할\s*일)", MatchOptions);
        private static readonly Regex Meetings = new Regex(@"회의(?!록|실)|미팅|\bmeeting\b", MatchOptions);
        private static readonly Regex TaskWords = new Regex(@"할\s*일|해야\s*할|\bto[\s-]*do\b|후속\s*조치", MatchOptions);
        private static readonly Regex WorkActions = new Regex(@"준비|정리|작성|검토|확인|제출|공유|점검", MatchOptions);
        private static readonly Regex MeetingPrep = new Regex(@"(?:회의|미팅)\s*(?:(?:자료|안건|발표)\s*)?(?:준비|작성|정리|송부|제출|검토|확인)", MatchOptions);
        private static readonly Regex LeadingClock = new Regex(@"^[0-9]{1,2}:[0-9]{1,2}$", RegexOptions.CultureInvariant);
        private static readonly Regex Customer = new Regex(@"고객|발주처|삼성|\b(?:customer|client|samsung)\b", MatchOptions);
        private static readonly Regex Discussion = new Regex(@"회의(?!록|실)|미팅|협의|정례회|킥오프|\b(?:meeting|kick[ -]?off)\b", MatchOptions);
        private static readonly Regex Drawing = new Regex(@"도면|회로도|배선도|결선도|단선도|전장\s*설계|(?:회로|배선|제어반|판넬|패널)\s*설계|\b(?:eplan|schematics?|wiring diagram)\b", MatchOptions);

        internal static WorkLine Parse(string line, bool dated)
        {
            var title = (line ?? "").Trim();
            var category = StripPrefix(ref title);
            var time = "";
            if (dated && title.Length > 0)
            {
                var parts = title.Split((char[])null, 2, StringSplitOptions.RemoveEmptyEntries);
                var first = parts[0].Normalize(NormalizationForm.FormKC);
                if (LeadingClock.IsMatch(first))
                {
                    time = first;
                    title = parts.Length > 1 ? parts[1].Trim() : "";
                    if (category == WorkCategory.Automatic) category = StripPrefix(ref title);
                }
            }
            return new WorkLine { Title = title, Time = time, ExplicitCategory = category };
        }

        internal static WorkCategory ForTitle(string title, WorkCategory selected, bool taskList = false)
        {
            if (selected != WorkCategory.Automatic && (!taskList || IsTask(selected))) return selected;
            title = title ?? "";
            var meeting = Meetings.IsMatch(title) || (Customer.IsMatch(title) && Discussion.IsMatch(title));
            var task = TaskWords.IsMatch(title) || MeetingPrep.IsMatch(title);
            if (NextWeek.IsMatch(title) && (taskList || !meeting || task || WorkActions.IsMatch(title)))
                return WorkCategory.NextWeekTask;
            if (taskList || task) return WorkCategory.Task;
            return meeting ? WorkCategory.Meeting : WorkCategory.Schedule;
        }

        internal static bool IsTask(WorkCategory category)
        {
            return category == WorkCategory.Task || category == WorkCategory.NextWeekTask;
        }

        internal static string Label(WorkCategory category)
        {
            switch (category)
            {
                case WorkCategory.Meeting: return "회의";
                case WorkCategory.Task: return "할 일";
                case WorkCategory.NextWeekTask: return "차주 할 일";
                case WorkCategory.Schedule: return "일정";
                case WorkCategory.Note: return "메모";
                default: return "자동 분류";
            }
        }

        // Persisted enum values have stable numbers. Old assignment records used 3.
        internal static DesignActivity StoredActivity(DesignActivity value)
        {
            return (int)value == 3 ? DesignActivity.General : value;
        }

        internal static DesignActivity ActivityFor(string title, DesignActivity selected)
        {
            if (selected != DesignActivity.Automatic) return selected;
            var text = (title ?? "").Normalize(NormalizationForm.FormKC);
            if (Customer.IsMatch(text) && Discussion.IsMatch(text)) return DesignActivity.CustomerMeeting;
            if (Drawing.IsMatch(text)) return DesignActivity.Drawing;
            return DesignActivity.General;
        }

        internal static string ActivityLabel(DesignActivity activity)
        {
            switch (activity)
            {
                case DesignActivity.CustomerMeeting: return "고객사 회의";
                case DesignActivity.Drawing: return "도면 설계";
                case DesignActivity.Approval: return "승인";
                case DesignActivity.Purchase: return "발주";
                case DesignActivity.PanelBuild: return "제작";
                case DesignActivity.Commission: return "시운전";
                case DesignActivity.Family: return "가족";
                case DesignActivity.Social: return "모임";
                default: return "";
            }
        }

        private static WorkCategory StripPrefix(ref string title)
        {
            var prefix = Prefix.Match(title);
            if (!prefix.Success) return WorkCategory.Automatic;
            title = title.Substring(prefix.Length).Trim();
            var label = prefix.Groups["label"].Value;
            if (label == "일정") return WorkCategory.Schedule;
            if (label == "메모") return WorkCategory.Note;
            if (label.StartsWith("차주", StringComparison.Ordinal) || label.StartsWith("다음", StringComparison.Ordinal) ||
                label.StartsWith("내주", StringComparison.Ordinal))
                return WorkCategory.NextWeekTask;
            return Meetings.IsMatch(label) ? WorkCategory.Meeting : WorkCategory.Task;
        }
    }
}
