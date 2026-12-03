using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WorkCalendar
{
    public enum SubscriptionView { Unsorted, Work, Life }
    public enum CalendarAttachment { None, Busy, Details }

    public sealed class SubscriptionChoice
    {
        public SubscriptionView View { get; set; }
        public CalendarAttachment AI { get; set; }

        internal static SubscriptionChoice Valid(SubscriptionChoice value)
        {
            var view = value == null || !Enum.IsDefined(typeof(SubscriptionView), value.View) ? SubscriptionView.Unsorted : value.View;
            var ai = value == null || !Enum.IsDefined(typeof(CalendarAttachment), value.AI) ? CalendarAttachment.None : value.AI;
            if (view != SubscriptionView.Work && ai == CalendarAttachment.Details) ai = CalendarAttachment.None;
            return new SubscriptionChoice { View = view, AI = ai };
        }
    }

    public sealed class SubscriptionOptions
    {
        public Dictionary<string, SubscriptionChoice> Calendars { get; set; }
        public string[] Excluded { get; set; }
    }

    internal sealed class CalendarSource
    {
        internal readonly string Key, Name, Provider, AddressHint;
        internal CalendarSource(string key, string name, string provider, string hint = null)
        { Key = key; Name = name; Provider = provider; AddressHint = hint; }

        internal static string KeyFor(string kind, string value)
        {
            using (var sha = SHA256.Create())
                return kind + "-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", "");
        }
    }

    internal sealed class SubscriptionPolicy
    {
        private readonly string path;
        private Dictionary<string, SubscriptionChoice> choices = new Dictionary<string, SubscriptionChoice>(StringComparer.Ordinal);
        private HashSet<string> excluded = new HashSet<string>(StringComparer.Ordinal);
        internal string LoadProblem { get; private set; }

        internal SubscriptionPolicy(string path)
        {
            this.path = path;
            try
            {
                if (!File.Exists(path)) return;
                var data = CloudJson.Read<SubscriptionOptions>(File.ReadAllText(path, Encoding.UTF8));
                if (data == null) throw new InvalidDataException();
                if (data.Calendars != null) choices = data.Calendars;
                if (data.Excluded != null) excluded = new HashSet<string>(data.Excluded, StringComparer.Ordinal);
            }
            catch (Exception) { LoadProblem = "공유 설정을 읽을 수 없어 구독 일정의 AI 첨부를 껐습니다."; }
        }

        internal SubscriptionChoice Get(string key)
        {
            SubscriptionChoice value;
            choices.TryGetValue(key, out value);
            return SubscriptionChoice.Valid(value);
        }

        internal void Set(string key, SubscriptionView view, CalendarAttachment ai)
        {
            var next = new Dictionary<string, SubscriptionChoice>(choices, StringComparer.Ordinal);
            next[key] = SubscriptionChoice.Valid(new SubscriptionChoice { View = view, AI = ai });
            Save(next, excluded);
        }

        internal void Exclude(CalendarEntry entry, bool hide)
        {
            var next = new HashSet<string>(excluded, StringComparer.Ordinal);
            var key = EventKey(entry);
            if (hide) next.Add(key); else next.Remove(key);
            Save(choices, next);
        }

        private static string EventKey(CalendarEntry eventItem)
        { return CalendarSource.KeyFor("event", eventItem.SubscriptionKey + "\n" + eventItem.Id); }

        internal CalendarEntry Apply(CalendarEntry raw)
        {
            if (String.IsNullOrEmpty(raw.SubscriptionKey)) return raw;
            var choice = Get(raw.SubscriptionKey);
            var entry = raw.Copy();
            entry.SubscriptionView = choice.View;
            entry.Attachment = choice.AI;
            entry.ExcludeFromAI = excluded.Count > 0 && excluded.Contains(EventKey(entry));
            return entry;
        }

        private void Save(Dictionary<string, SubscriptionChoice> next, HashSet<string> exceptions)
        {
            var text = CloudJson.Write(new SubscriptionOptions { Calendars = next, Excluded = exceptions.OrderBy(x => x, StringComparer.Ordinal).ToArray() });
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var pending = path + "." + Guid.NewGuid().ToString("N") + ".new";
            try
            {
                File.WriteAllText(pending, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
                choices = next; excluded = exceptions; LoadProblem = null;
            }
            finally { if (File.Exists(pending)) File.Delete(pending); }
        }

        internal static bool SharesDetails(CalendarEntry entry)
        {
            return entry != null && entry.SubscriptionKey != null && !entry.ExcludeFromAI &&
                entry.Attachment == CalendarAttachment.Details && CalendarVisibility.Details(CalendarAudience.Work, entry);
        }

        internal static CalendarEntry ForAI(CalendarEntry entry)
        {
            if (entry == null || entry.IsTask || entry.IsBusyPlaceholder) return null;
            if (String.IsNullOrEmpty(entry.SubscriptionKey)) return CalendarVisibility.Personal(entry.Activity) || entry.SourcePrivate ? null : entry;
            if (entry.ExcludeFromAI) return null;
            if (entry.Attachment == CalendarAttachment.Busy)
                return entry.ShowAsFree ? null : new CalendarEntry { Title = "바쁨", Start = entry.Start, End = entry.End, AllDay = entry.AllDay };
            return SharesDetails(entry) ? entry : null;
        }
    }
}
