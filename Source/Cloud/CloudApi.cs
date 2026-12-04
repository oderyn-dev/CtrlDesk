using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace WorkCalendar
{
    internal sealed class CloudApi
    {
        private readonly HttpClient http;

        internal CalendarSource[] Sources { get; private set; }

        internal CloudApi(HttpClient http) { this.http = http; }

        internal async Task<CalendarEntry[]> ReadGoogle(string token, DateTime from, DateTime until, CancellationToken cancel)
        {
            var calendars = new List<GoogleCalendar>();
            string page = null;
            var calendarPages = new HashSet<string>(StringComparer.Ordinal);
            do
            {
                var url = "https://www.googleapis.com/calendar/v3/users/me/calendarList?maxResults=250&minAccessRole=reader" +
                    "&fields=nextPageToken,items(id,summary,summaryOverride,selected,primary)" + PageParameter(page);
                var result = await Get<GoogleCalendarPage>(url, token, cancel).ConfigureAwait(false);
                if (result.items != null)
                    calendars.AddRange(result.items.Where(item => item != null &&
                        !String.IsNullOrEmpty(item.id) && (item.primary || item.selected)));
                page = CheckPage(result.nextPageToken, calendarPages);
            } while (!String.IsNullOrEmpty(page));

            var events = new Dictionary<string, CalendarEntry>(StringComparer.Ordinal);
            foreach (var calendar in calendars)
            {
                var key = CalendarSource.KeyFor("google", calendar.id);
                page = null;
                var eventPages = new HashSet<string>(StringComparer.Ordinal);
                do
                {
                    var url = "https://www.googleapis.com/calendar/v3/calendars/" + Escape(calendar.id) + "/events" +
                        "?singleEvents=true&orderBy=startTime&maxResults=2500&timeMin=" + Escape(WireDate(from)) +
                        "&timeMax=" + Escape(WireDate(until)) +
                        "&fields=nextPageToken,items(id,status,summary,description,location,visibility,transparency,attendees(self,responseStatus),start(date,dateTime),end(date,dateTime))" +
                        PageParameter(page);
                    var result = await Get<GoogleEventPage>(url, token, cancel).ConfigureAwait(false);
                    foreach (var item in result.items ?? new GoogleEvent[0])
                    {
                        DateTime start, end;
                        if (item == null || String.IsNullOrEmpty(item.id) || item.status == "cancelled" ||
                            !TryGoogleDate(item.start, out start))
                            continue;
                        if (!TryGoogleDate(item.end, out end) || end < start)
                            end = String.IsNullOrEmpty(item.start.date) ? start : start.AddDays(1);
                        var id = calendar.id + "\n" + item.id;
                        events[id] = new CalendarEntry
                        {
                            SubscriptionKey = key, SourcePrivate = item.visibility == "private" || item.visibility == "confidential",
                            Id = id, Calendar = CloudText.Label(calendar.summaryOverride, CloudText.Label(calendar.summary, "Google Calendar")),
                            Title = CloudText.Label(item.summary, "(제목 없는 일정)"),
                            Activity = WorkClassification.ActivityFor(item.summary, DesignActivity.Automatic),
                            ShowAsFree = item.transparency == "transparent" || (calendar.primary && item.attendees != null &&
                                item.attendees.Any(person => person != null && person.self && person.responseStatus == "declined")),
                            Start = start, End = end, AllDay = !String.IsNullOrEmpty(item.start.date),
                            StartUtc = start.Kind == DateTimeKind.Local ? (DateTime?)start.ToUniversalTime() : null,
                            EndUtc = end.Kind == DateTimeKind.Local ? (DateTime?)end.ToUniversalTime() : null,
                            Description = CloudText.Plain(item.description, true), Location = item.location
                        };
                    }
                    page = CheckPage(result.nextPageToken, eventPages);
                } while (!String.IsNullOrEmpty(page));
            }
            Sources = calendars.Select(c => new CalendarSource(CalendarSource.KeyFor("google", c.id),
                CloudText.Label(c.summaryOverride, CloudText.Label(c.summary, "Google Calendar")), "Google", c.id)).ToArray();
            return events.Values.OrderBy(item => item.Start).ToArray();
        }

        private async Task<T> Get<T>(string url, string token, CancellationToken cancel)
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, url))
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using (var response = await http.SendAsync(request, cancel).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode)
                        throw new CloudRequestException(response.StatusCode);
                    return CloudJson.Read<T>(await response.Content.ReadAsStringAsync().ConfigureAwait(false));
                }
            }
        }

        private static bool TryGoogleDate(GoogleDate data, out DateTime date)
        {
            date = default(DateTime);
            if (data == null) return false;
            if (!String.IsNullOrEmpty(data.date))
                return DateTime.TryParseExact(data.date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
            DateTimeOffset offset;
            if (!DateTimeOffset.TryParse(data.dateTime, CultureInfo.InvariantCulture, DateTimeStyles.None, out offset))
                return false;
            date = offset.LocalDateTime;
            return true;
        }

        private static string WireDate(DateTime local)
        {
            return new DateTimeOffset(local.Date).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture);
        }

        internal static string Escape(string value) { return Uri.EscapeDataString(value ?? ""); }
        private static string PageParameter(string value) { return String.IsNullOrEmpty(value) ? "" : "&pageToken=" + Escape(value); }

        private static string CheckPage(string page, HashSet<string> previous)
        {
            if (!String.IsNullOrEmpty(page) && !previous.Add(page))
                throw new CloudRequestException("Google Calendar 응답의 페이지 순서를 확인하지 못했어요.");
            return page;
        }

        public sealed class GoogleCalendarPage
        {
            public GoogleCalendar[] items { get; set; }
            public string nextPageToken { get; set; }
        }
        public sealed class GoogleCalendar
        {
            public string id { get; set; }
            public string summary { get; set; }
            public string summaryOverride { get; set; }
            public bool primary { get; set; }
            public bool selected { get; set; }
        }
        public sealed class GoogleEventPage
        {
            public GoogleEvent[] items { get; set; }
            public string nextPageToken { get; set; }
        }
        public sealed class GoogleEvent
        {
            public string id { get; set; }
            public string status { get; set; }
            public string visibility { get; set; }
            public string transparency { get; set; }
            public GoogleAttendee[] attendees { get; set; }
            public string summary { get; set; }
            public string description { get; set; }
            public string location { get; set; }
            public GoogleDate start { get; set; }
            public GoogleDate end { get; set; }
        }
        public sealed class GoogleAttendee
        {
            public bool self { get; set; }
            public string responseStatus { get; set; }
        }
        public sealed class GoogleDate
        {
            public string date { get; set; }
            public string dateTime { get; set; }
        }
    }

    internal static class CloudJson
    {
        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        }
        internal static T Read<T>(string input) { return Serializer().Deserialize<T>(input); }
        internal static string Write<T>(T input) { return Serializer().Serialize(input); }
    }

    internal sealed class CloudRequestException : Exception
    {
        internal readonly HttpStatusCode? Status;

        internal CloudRequestException(string description) : base(description) { }
        internal CloudRequestException(HttpStatusCode status)
            : base("서버가 HTTP " + (int)status + "을 응답했어요.")
        {
            Status = status;
        }
    }
}
