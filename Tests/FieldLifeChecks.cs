using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CtrlDesk;

internal static class FieldLifeChecks
{
    private static int count;
    private static void Check(bool ok, string caseName)
    {
        if (!ok) throw new InvalidOperationException(caseName);
        Console.WriteLine("PASS " + (++count) + " " + caseName);
    }

    private static T Await<T>(Task<T> request)
    {
        if (!request.IsCompleted)
        {
            var frame = new DispatcherFrame();
            var dispatcher = Dispatcher.CurrentDispatcher;
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            timeout.Tick += delegate { frame.Continue = false; };
            timeout.Start();
            request.ContinueWith(t => dispatcher.BeginInvoke(new Action(() => frame.Continue = false)), TaskScheduler.Default);
            try { Dispatcher.PushFrame(frame); } finally { timeout.Stop(); }
        }
        if (!request.IsCompleted) throw new TimeoutException("Fixture request did not finish");
        return request.GetAwaiter().GetResult();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            var root = Path.Combine(args[0], "field-life");
            Directory.CreateDirectory(root);
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
            var prefs = new DesktopPreferences(Path.Combine(root, "layout.json"));
            var database = Path.Combine(root, "planner.json");
            var store = new PlannerStore(database);
            using (var cloud = new CloudLibrary(app.Dispatcher, root))
            {
                WorkAndLife(root, prefs, database, store, cloud);
                CitiesAndWeather(root, prefs);
                Questions(root, store);
                ReviewRetry(root);
                ScopedPreview(root);
                RetiredService(root);
                WeekPreview(root);
                DesktopCalendar(root, prefs, store, cloud);
                SearchAndReminders(root, cloud);
                ConflictBoundaries();
                GoogleAvailability();
            }
            app.Shutdown();
            Console.WriteLine(count + " field and life checks passed");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine(e); return 1; }
    }

    private static void WorkAndLife(string root, DesktopPreferences prefs, string path, PlannerStore store, CloudLibrary cloud)
    {
        var day = new DateTime(2026, 12, 7);
        var drawing = "가상 도면 R02 수정";
        store.AddQuickAppointment(day, "09:30 가상 고객 A 승인 회의");
        var meeting = store.Events.Single();
        var stale = store.Meeting(meeting);
        var desk = new ProjectDesk(store, cloud, new FolderArchive(Path.Combine(root, "자료")), null, delegate {});
        WindowProbe.Isolate(desk);
        desk.Open("회의·회신", day, meeting.Id);
        WindowProbe.Named<TextBox>(desk, "고객사 · 프로젝트").Text = "가상 고객 A / 검사기";
        WindowProbe.Named<TextBox>(desk, "회신 담당자").Text = "가상 담당자 민";
        WindowProbe.Named<DatePicker>(desk, "다음 회신 확인일").SelectedDate = day.AddDays(1);
        WindowProbe.Named<TextBox>(desk, "확인할 질문").Text = "단자대 표기 변경 확인";
        WindowProbe.Named<TextBox>(desk, "할 일로 보낼 조치").Text = drawing;
        WindowProbe.Named<DatePicker>(desk, "조치 마감일 · 선택").SelectedDate = day.AddDays(2);
        WindowProbe.Click(desk, "조치 추가");
        var note = store.Meeting(meeting);
        var action = store.Task(note.ActionIds.Single());
        Check(action.Title == drawing && action.DueDay == "2026-12-09" && store.Tasks.Length == 1 && note.Project.Contains("검사기"),
            "meeting form saves a linked drawing task with its actual deadline");
        Check(store.AddMeetingAction(stale, drawing, day.AddDays(2)).Id == action.Id && store.Tasks.Length == 1,
            "retry from an older copy does not create a second task");
        var follow = store.AddMeetingAction(stale, "가상 배정표 전달", day.AddDays(3));
        WindowProbe.Named<TextBox>(desk, "받은 회신").Text = "가상 승인 회신 도착";
        WindowProbe.Click(desk, "회의 기록 저장");
        Check(store.Meeting(meeting).ActionIds.Contains(follow.Id) && !store.Task(action.Id).Done, "customer reply preserves concurrent links and leaves drawing outstanding");
        WindowProbe.Snap(desk, root, "회의 회신");
        desk.Open("업무 진척", day);
        WindowProbe.Idle();
        Func<string, bool> has = t => WindowProbe.All<TextBlock>(desk).Any(x => x.IsVisible && x.Text.Contains(t));
        Check(has("조치 완료 0 / 2") && has("후속 확인 1") && has("판정 대기"), "a received reply remains pending until an explicit approval and does not complete drawing work");
        var done = WindowProbe.Named<CheckBox>(desk, "조치 완료 · " + drawing);
        done.IsChecked = true;
        done.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent));
        WindowProbe.Idle();
        Check(store.Task(action.Id).Done && has("조치 완료 1 / 2"), "progress checkbox completes the same item shown in the task list");
        store.SetDone(follow.Id, true);
        WindowProbe.Idle();
        Check(has("조치 완료 2 / 2"), "open progress tab reacts to completion from another window");
        var reopened = new PlannerStore(path);
        Check(reopened.Meeting(meeting).ActionIds.Length == 2 && reopened.Task(action.Id).Done && reopened.Meeting(meeting).Answer.Contains("도착"), "project, answer and task status survive reopening");
        WindowProbe.Snap(desk, root, "업무 진척");

        Check(!has("현장 인원"), "project navigation offers no staffing screen");
        desk.Open("자료 이력", day);
        WindowProbe.Snap(desk, root, "자료 이력");
        desk.Close();

        store.Save(new PlannerAppointment { Day = "2026-12-07", Title = "가상 본사 화상회의", StartsAt = "18:30", EndsAt = "19:30", Category = WorkCategory.Meeting });
        store.AddQuickAppointment(day, "[가족] 19:00 가족 저녁 예약");
        store.AddQuickAppointment(day, "[모임] 20:00 동료 모임");
        store.AddQuickTask("[가족] 부모님께 전화하기");
        var family = store.Events.Single(e => e.Activity == DesignActivity.Family);
        var social = store.Events.Single(e => e.Activity == DesignActivity.Social);
        Check(family.Start.Hour == 19 && family.Title == "가족 저녁 예약" && social.Start.Hour == 20, "inline family and social entries retain dates and titles");
        var work = CalendarVisibility.Grid(store.Events, CalendarAudience.Work).ToArray();
        var busy = work.Single(e => e.IsBusyPlaceholder && e.Start == family.Start);
        Check(busy.Title == "개인 일정 · 바쁨" && !busy.IsLocal && busy.Description == null && busy.Location == null &&
            !work.Any(e => e.Title == social.Title), "work grid masks private details while preserving occupied time");
        Check(CalendarVisibility.Grid(store.Events, CalendarAudience.Life).Count() == 2 &&
            store.Tasks.Count(t => CalendarVisibility.Includes(CalendarAudience.Life, t.Activity)) == 1, "life view includes family and social entries and only its own tasks");
        Check(CalendarVisibility.Overlaps(store.Events, day).SequenceEqual(new[] { "19:00" }), "timed family booking conflicts with work; a start-only event does not get an invented end time");
        var boundary = family.Start.AddMinutes(30);
        var spans = new[] { new CalendarEntry { Start = day.AddHours(18), End = boundary }, new CalendarEntry { Activity = DesignActivity.Family, Start = family.Start, End = day.AddHours(20) } };
        Check(CalendarVisibility.Overlaps(spans, day).Single() == "19:00–19:30", "overlap shows only the shared portion of timed blocks");
        spans[1].Start = boundary;
        Check(CalendarVisibility.Overlaps(spans, day).Length == 0, "back-to-back personal and professional activities do not conflict");
        var context = AssistantContext.Build(store, day, AssistantScope.ThisWeek | AssistantScope.OpenTasks);
        Check(context.Contains(meeting.Title) && !context.Contains(family.Title) && !context.Contains(social.Title) && !context.Contains("부모님"), "selected work context excludes household and social entries");
        var prefsLife = prefs.Size.Copy();
        prefsLife.Audience = CalendarAudience.Life;
        prefs.Apply(prefsLife);
        prefs.Save();
        var editor = new PlannerEditor(store, prefs);
        editor.Appointment(day);
        WindowProbe.Idle();
        var eventForm = Application.Current.Windows.Cast<Window>().First(w => w.Title == "일정 추가");
        Check(WindowProbe.All<ComboBox>(eventForm).Any(c => Equals(c.SelectedValue, DesignActivity.Family)), "full editor defaults to family when opened from life view");
        var when = WindowProbe.All<DatePicker>(eventForm).First(p => p.IsEnabled);
        var dateText = (System.Windows.Controls.Primitives.DatePickerTextBox)when.Template.FindName("PART_TextBox", when);
        Check(dateText.Text.Length > 0 && Equals(dateText.Foreground, when.Foreground), "date text inherits the input foreground and shows its selected value");
        var calendarButton = (Button)when.Template.FindName("PART_Button", when);
        calendarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        WindowProbe.Idle();
        Check(when.IsDropDownOpen, "date icon opens the built-in calendar picker");
        when.IsDropDownOpen = false;
        WindowProbe.Snap(eventForm, root, "일정 편집");
        eventForm.Close();
        editor.Task();
        WindowProbe.Idle();
        var taskForm = Application.Current.Windows.Cast<Window>().First(w => w.Title == "할 일 추가");
        WindowProbe.Snap(taskForm, root, "할 일 편집");
        taskForm.Close();
    }

    private static UnifiedHit[] WaitForHits(ListBox list, int expected)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (list.Items.Count != expected && elapsed.Elapsed < TimeSpan.FromSeconds(5))
        {
            WindowProbe.Idle();
            Thread.Sleep(10);
        }
        return list.Items.Cast<ListBoxItem>().Select(row => (UnifiedHit)row.Tag).ToArray();
    }

    private static void SearchAndReminders(string root, CloudLibrary cloud)
    {
        const string code = "ECO-QA-417";
        var day = new DateTime(2026, 12, 7);
        var archive = Path.Combine(root, "검색 자료");
        var archiveDay = Path.Combine(archive, "2026-12", "07");
        Directory.CreateDirectory(archiveDay);
        var log = Path.Combine(archiveDay, "현장 확인.md");
        File.WriteAllText(log, code + " 단자대 변경 확인", Encoding.UTF8);
        var database = Path.Combine(root, "search-planner.json");
        var store = new PlannerStore(database);
        store.AddQuickAppointment(day, "09:30 " + code + " 고객 도면 회의");
        store.AddQuickTask(code + " 도면 수정");
        store.AddQuickAppointment(day, "[가족] 19:00 " + code + " 가족 저녁 예약");
        store.AddQuickTask("[가족] " + code + " 부모님 연락");
        var layout = Path.Combine(root, "search-layout.json");
        var prefs = new DesktopPreferences(layout);
        var size = prefs.Size.Copy();
        size.Audience = CalendarAudience.All;
        prefs.Apply(size);
        bool stalePrivateRows;
        using (var window = new SearchWindow(cloud, store, new PlannerEditor(store, prefs), prefs))
        {
            WindowProbe.Isolate(window);
            window.ArchiveRoot = archive;
            // Open() normally places this window at the user's desk. Keep this fixture off screen.
            window.LocationChanged += delegate { if (window.Left != -4800) window.Left = -4800; };
            window.Open(code);
            var list = WindowProbe.All<ListBox>(window).Single();
            var all = WaitForHits(list, 5);
            Check(all.Count(h => h.Event != null) == 2 && all.Count(h => h.Task != null) == 2 &&
                all.Count(h => h.FilePath == log && h.Excerpt.Contains("단자대 변경")) == 1,
                "one equipment-code search finds both appointments, both tasks and text inside the archived field note");
            window.Hide();
            size = prefs.Size.Copy();
            size.Audience = CalendarAudience.Work;
            prefs.Apply(size);
            window.Open(null);
            stalePrivateRows = list.Items.Cast<ListBoxItem>().Select(row => (UnifiedHit)row.Tag)
                .Any(h => h.Name.Contains("가족") || h.Name.Contains("부모님"));
            var work = WaitForHits(list, 3);
            Check(work.Length == 3 && work.Any(h => h.FilePath == log) && work.Any(h => h.Name.Contains("고객 도면 회의")) &&
                work.Any(h => h.Name.Contains("도면 수정")), "work search returns exactly the meeting, drawing task and field note");
            window.Width = 360;
            WindowProbe.Idle();
            var rows = list.Items.Cast<ListBoxItem>().ToArray();
            var meetingRow = rows.Single(row => ((UnifiedHit)row.Tag).Event != null);
            var title = WindowProbe.All<TextBlock>(meetingRow).Single(t => t.Text == ((UnifiedHit)meetingRow.Tag).Name);
            var details = WindowProbe.All<TextBlock>(meetingRow).Single(t => t.Text.Contains("09:30"));
            Check(title.ActualWidth > 250 && title.TranslatePoint(new Point(0, title.ActualHeight), meetingRow).Y <=
                details.TranslatePoint(new Point(), meetingRow).Y + 1, "a narrow search window gives the meeting title a full line above the time");
            var fileRow = rows.Single(row => ((UnifiedHit)row.Tag).FilePath == log);
            Check(((UnifiedHit)fileRow.Tag).Location == "2026-12 › 07" && Equals(fileRow.ToolTip, log),
                "work archive results show the date folders and keep the full path on hover");
            UnifiedHit opened = null;
            window.OpenHit = hit => opened = hit;
            var query = WindowProbe.Named<TextBox>(window, "일정·할 일 검색어");
            Keyboard.Focus(query);
            foreach (var key in new[] { Key.Down, Key.Enter })
                query.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(query), 0, key)
                    { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Check(opened != null && opened.Task != null && opened.Name.Contains("도면 수정"),
                "Down and Enter from the query open the selected drawing task in the same result list");
            WindowProbe.Snap(window, root, "업무 통합 검색");
            size = prefs.Size.Copy();
            size.Audience = CalendarAudience.Life;
            prefs.Apply(size);
            prefs.Save();
            var life = WaitForHits(list, 2);
            Check(life.Length == 2 && life.Any(h => h.Name.Contains("가족 저녁")) && life.Any(h => h.Name.Contains("부모님")),
                "changing an open search to life shows only the household event and task");
        }
        var reopened = new PlannerStore(database);
        var family = reopened.Events.Single(e => e.Activity == DesignActivity.Family);
        Check(new DesktopPreferences(layout).Size.Audience == CalendarAudience.Life && family.Title.Contains("가족 저녁") &&
            reopened.Tasks.Length == 2, "fresh planner and preferences restore the private title, both tasks and last selected scope");
        var tick = family.Start.AddMinutes(-10);
        var entries = new[] { family };
        var heard = new HashSet<string>();
        var workDue = Reminders.Due(entries, tick, 10, heard, CalendarAudience.Work);
        Check(workDue.Length == 1 && Reminders.Message(workDue, tick).Contains("19:00 개인 일정 · 바쁨") &&
            !Reminders.Message(workDue, tick).Contains(code), "a 10-minute reminder in work view hides the household title and equipment code");
        var repeatedInAll = Reminders.Due(entries, tick.AddSeconds(30), 10, heard, CalendarAudience.All);
        heard.Clear();
        var lifeDue = Reminders.Due(entries, tick, 10, heard, CalendarAudience.Life);
        var repeatedInWork = Reminders.Due(entries, tick.AddSeconds(30), 10, heard, CalendarAudience.Work);
        Check(lifeDue.Length == 1 && Reminders.Message(lifeDue, tick).Contains(family.Title),
            "the same appointment first announced in life view shows its original title");
        Console.WriteLine("Scope switch observations: stale household search rows = " + stalePrivateRows +
            ", repeat reminders work to all = " + repeatedInAll.Length + ", life to work = " + repeatedInWork.Length);
        Check(!stalePrivateRows, "reopening a hidden search in work view never shows or selects a previous household result");
        Check(repeatedInAll.Length == 0 && repeatedInWork.Length == 0, "switching between work and personal scopes does not announce the same appointment twice");
        var memo = new CalendarEntry { Id = "private-memo", Title = "개인 준비 메모", IsLocal = true, Category = WorkCategory.Note,
            Activity = DesignActivity.Family, Start = family.Start, End = family.Start };
        Check(Reminders.Due(new[] { memo }, tick, 10, new HashSet<string>(), CalendarAudience.Work).Length == 0 &&
            Reminders.Briefing(new[] { memo }, new TodoEntry[0], tick, CalendarAudience.Work).Contains("오늘 일정 없음"),
            "a household memo does not turn into an appointment notification or a morning briefing item in work view");
        family.Start = family.Start.AddHours(1);
        family.End = family.Start;
        Check(Reminders.Due(entries, tick.AddHours(1), 10, heard, CalendarAudience.Work).Length == 1,
            "rescheduling a previously announced appointment still triggers a reminder at the new time");
    }

    private sealed class TestHttp : HttpMessageHandler
    {
        internal Func<HttpRequestMessage, string, HttpResponseMessage> Reply;
        internal TaskCompletionSource<HttpResponseMessage> Pending;
        internal readonly List<string> Bodies = new List<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            Bodies.Add(body);
            var pending = Pending;
            if (pending != null)
            {
                using (cancel.Register(() => pending.TrySetCanceled())) return await pending.Task;
            }
            return Reply(request, body);
        }
    }

    private static HttpResponseMessage Response(string text, HttpStatusCode code = HttpStatusCode.OK)
    { return new HttpResponseMessage(code) { Content = new StringContent(text, Encoding.UTF8, "application/json") }; }

    private static void CitiesAndWeather(string root, DesktopPreferences prefs)
    {
        var bac = WeatherCity.Search("박닌").First();
        var seoul = WeatherCity.Search("서울").First();
        var instant = new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero);
        Check(bac.Country == "VN" && seoul.Country == "KR" && WeatherCity.Search("Bac Ninh").Contains(bac), "offline place search accepts Vietnamese names without accents and Korean names");
        Check(bac.Local(instant).Hour == 9 && seoul.Local(instant).Hour == 11 &&
            WeatherCity.Nearest(bac.Latitude, bac.Longitude).Id == bac.Id, "selected city's time zone and nearest-city matching");
        var paris = WeatherCity.Search("Paris").First(c => c.Zone == "Europe/Paris");
        Check(paris.Local(instant).Hour == 3 && paris.Local(instant.AddMonths(6)).Hour == 4, "travel clock respects daylight saving time without changing Windows zone");
        var config = new WeatherSettings(prefs);
        var window = new Window { Content = new ScrollViewer { Content = config, Margin = new Thickness(18) }, Background = Ui.Surface, Width = 530, Height = 650 };
        FormControls.StyleScrolling(window);
        WindowProbe.Isolate(window);
        window.Show();
        WindowProbe.Idle();
        WindowProbe.Click(window, "날씨 설정 적용");
        Check(prefs.Size.HomeCity == null, "initial weather setup waits for an explicit city");
        WindowProbe.Named<TextBox>(window, "기본 지역 검색").Text = "박닌";
        WindowProbe.Named<ListBox>(window, "기본 지역 검색 결과").SelectedItem = bac;
        WindowProbe.Click(window, "날씨 설정 적용");
        Check(prefs.Size.HomeCity == bac.Id && prefs.Size.WeatherMode == "home", "first city is saved from the native settings form");
        WindowProbe.Named<ComboBox>(window, "날씨 표시 방식").SelectedIndex = 1;
        WindowProbe.Named<TextBox>(window, "출장지 검색").Text = "서울";
        WindowProbe.Named<ListBox>(window, "출장지 검색 결과").SelectedItem = seoul;
        var last = seoul.Local(DateTimeOffset.UtcNow).Date.AddDays(3);
        WindowProbe.Named<DatePicker>(window, "출장 마지막 날").SelectedDate = last;
        WindowProbe.Click(window, "날씨 설정 적용");
        var saved = new DesktopPreferences(Path.Combine(root, "layout.json")).Size;
        Check(saved.HomeCity == bac.Id && saved.TravelCity == seoul.Id && WeatherCard.OnTrip(saved, last) && !WeatherCard.OnTrip(saved, last.AddDays(1)), "end of a Seoul trip restores the saved home city on the following local day");
        WindowProbe.Snap(window, root, "출장 날씨");
        window.Close();

        var times = Enumerable.Range(0, 6).Select(i => new {
            time = instant.AddHours(i).ToString("o"), data = new { instant = new { details = new { air_temperature = 22+i } },
            next_1_hours = new { details = new { precipitation_amount = i == 2 ? 1.25m : 0m } } } }).ToArray();
        var json = CloudJson.Write(new { properties = new { meta = new { updated_at = instant.ToString("o") }, timeseries = times } });
        var transport = new TestHttp();
        var directory = Path.Combine(root, "weather-cache");
        transport.Reply = delegate(HttpRequestMessage req, string body) {
            Check(req.RequestUri.Host == "api.met.no" && req.RequestUri.Query.Contains("lat=") && req.Headers.UserAgent.Any(), "city forecast uses an identified MET request");
            if (transport.Bodies.Count > 1)
            {
                Check(req.Headers.IfModifiedSince == instant.AddHours(-1), "expired city cache revalidates using last-modified");
                return new HttpResponseMessage(HttpStatusCode.NotModified);
            }
            var res = Response(json);
            res.Content.Headers.LastModified = instant.AddHours(-1);
            res.Content.Headers.Expires = instant.AddHours(1);
            return res;
        };
        using (var forecasts = new WeatherForecasts(directory, transport))
        {
            var data = Await(forecasts.Get(bac, instant));
            Check(data.Now(instant.ToUnixTimeSeconds()).Celsius == 22 && data.Rain(bac, instant.ToUnixTimeSeconds()).Contains("11:00–12:00  1.25 mm"), "local time, hourly temperature and rain amount rendered from forecast data");
            Await(forecasts.Get(bac, instant.AddHours(2)));
            Check(transport.Bodies.Count == 1, "same-city requests within three hours use the cache");
            var kept = Await(forecasts.Get(bac, instant.AddHours(3)));
            Check(transport.Bodies.Count == 2 && kept.Hours.Length == 6, "304 without an entity keeps previous forecast data");
            var missing = new CityForecast { Hours = new[] { new WeatherHour { At = instant.ToUnixTimeSeconds(), RainMm = null } } };
            Check(missing.Rain(bac, instant.ToUnixTimeSeconds()).Contains("자료 부족") && missing.Now(instant.AddHours(1).ToUnixTimeSeconds()) == null, "missing or expired hourly data is not reported as dry or current");
        }
        using (var cached = new WeatherForecasts(directory))
            Check(cached.Cached(bac).Hours.Length == 6 && cached.Cached(seoul) == null, "reopen offline with a city-specific cache");
    }

    private static void ConflictBoundaries()
    {
        var day = new DateTime(2026, 12, 8);
        var a = new CalendarEntry { Id = "customer", Start = day.AddHours(9), End = day.AddHours(10.5) };
        var b = new CalendarEntry { Id = "review", Start = day.AddHours(10), End = day.AddHours(11.5) };
        var c = new CalendarEntry { Id = "call", Start = day.AddHours(10.25), End = day.AddHours(11) };
        Check(CalendarVisibility.Overlaps(new[] { c, a, b }, day).SequenceEqual(new[] { "10:00–11:00" }),
            "three overlapping meetings make one continuous conflict, regardless of input order");
        Check(CalendarVisibility.Overlaps(new[] { a, b }, day, CalendarAudience.Life).Length == 0,
            "two work meetings do not disclose their overlap in life view");
        a.Activity = b.Activity = DesignActivity.Family;
        Check(CalendarVisibility.Overlaps(new[] { a, b }, day, CalendarAudience.Work).Length == 0 &&
            CalendarVisibility.Overlaps(new[] { a, b }, day, CalendarAudience.Life).Length == 1,
            "two private bookings appear as a conflict only in household or combined views");
        b.Activity = DesignActivity.General;
        Check(CalendarVisibility.Overlaps(new[] { a, b }, day, CalendarAudience.Life).SequenceEqual(new[] { "10:00–10:30" }) &&
            CalendarVisibility.Overlaps(new[] { a, b }, day, CalendarAudience.Work).SequenceEqual(new[] { "10:00–10:30" }),
            "a household and work conflict shares only its time in either view");
        var excluded = new[] {
            new CalendarEntry { IsLocal = true, Category = WorkCategory.Note },
            new CalendarEntry { AllDay = true }, new CalendarEntry { IsTask = true }, new CalendarEntry { ShowAsFree = true }
        };
        foreach (var item in excluded) { item.Start = a.Start; item.End = a.End; }
        Check(CalendarVisibility.Overlaps(excluded.Concat(new[] { a, a }), day).Length == 0,
            "notes, all-day entries, task dates, free events and the same event twice do not generate false conflicts");
        a.Start = b.Start = day.AddHours(15);
        a.End = a.Start;
        b.End = b.Start;
        Check(CalendarVisibility.Overlaps(new[] { a, b }, day).SequenceEqual(new[] { "15:00" }),
            "two start-only bookings report the instant without inventing a duration");
        a.Start = day.AddHours(23);
        a.End = day.AddDays(1).AddHours(1);
        b.Start = day.AddHours(23.5);
        b.End = day.AddDays(1).AddMinutes(15);
        Check(CalendarVisibility.Overlaps(new[] { a, b }, day).SequenceEqual(new[] { "23:30–24:00" }) &&
            CalendarVisibility.Overlaps(new[] { a, b }, day.AddDays(1)).SequenceEqual(new[] { "00:00–00:15" }),
            "an overnight overlap is clipped to the correct date on both days");
    }

    private static void GoogleAvailability()
    {
        var day = new DateTime(2026, 12, 8);
        var start = new { dateTime = new DateTimeOffset(day.AddHours(9)).ToString("o", CultureInfo.InvariantCulture) };
        var end = new { dateTime = new DateTimeOffset(day.AddHours(10)).ToString("o", CultureInfo.InvariantCulture) };
        var events = new object[] {
            new { id = "free", summary = "참고용 공지", start, end, transparency = "transparent" },
            new { id = "busy", summary = "고객 회의", start, end, transparency = "opaque" },
            new { id = "default", summary = "도면 검토", start, end },
            new { id = "declined", summary = "내가 거절한 초대", start, end, attendees = new[] { new { self = true, responseStatus = "declined" } } },
            new { id = "other", summary = "다른 사람이 거절한 회의", start, end, attendees = new[] { new { self = false, responseStatus = "declined" } } },
            new { id = "cancelled", summary = "취소한 회의", start, end, status = "cancelled" }
        };
        string requested = "";
        var handler = new TestHttp { Reply = (request, body) => {
            if (request.RequestUri.AbsolutePath.EndsWith("/calendarList", StringComparison.Ordinal))
                return Response(CloudJson.Write(new { items = new[] {
                    new { id = "fixture", summary = "가상 달력", primary = true, selected = true },
                    new { id = "shared", summary = "팀 공유 달력", primary = false, selected = true }
                } }));
            requested = Uri.UnescapeDataString(request.RequestUri.Query);
            if (request.RequestUri.AbsolutePath.Contains("/shared/"))
                return Response(CloudJson.Write(new { items = new[] { new { id = "team", summary = "공유 달력 소유자의 회신", start, end,
                    attendees = new[] { new { self = true, responseStatus = "declined" } } } } }));
            return Response(CloudJson.Write(new { items = events }));
        }};
        using (var http = new HttpClient(handler))
        {
            var imported = Await(new CloudApi(http).ReadGoogle("fixture", day, day.AddDays(1), CancellationToken.None));
            var free = imported.Single(e => e.Title == "참고용 공지");
            var declined = imported.Single(e => e.Title == "내가 거절한 초대");
            Console.WriteLine("Google availability: free = " + free.ShowAsFree + ", self declined = " + declined.ShowAsFree);
            Check(requested.Contains("transparency") && requested.Contains("attendees(self,responseStatus)") &&
                free.ShowAsFree && declined.ShowAsFree, "Google read-only import requests availability and preserves free and self-declined events as nonblocking");
            var busy = imported.Single(e => e.Title == "고객 회의");
            Check(imported.Length == 6 && !busy.ShowAsFree && !imported.Single(e => e.Title == "도면 검토").ShowAsFree &&
                !imported.Single(e => e.Title == "다른 사람이 거절한 회의").ShowAsFree && !imported.Single(e => e.Calendar == "팀 공유 달력").ShowAsFree,
                "default, opaque and another attendee's decline remain busy while cancelled events are omitted");
            Check(CalendarVisibility.Overlaps(new[] { busy, free, declined }, day).Length == 0 &&
                FreeTime.Find(new[] { free, declined }, day.AddHours(9), TimeSpan.FromHours(1), day.AddHours(11)) == day.AddHours(9),
                "Google informational and declined events remain readable without blocking conflict or free-hour calculations");
        }
    }

    private static void DesktopCalendar(string root, DesktopPreferences prefs, PlannerStore store, CloudLibrary cloud)
    {
        var fixtureDay = new DateTime(2026, 12, 7);
        var workday = fixtureDay.AddDays(1);
        var dayKey = PlannerStore.DayKey(workday);
        store.Save(new PlannerAppointment { Day = dayKey, Title = "가상 고객 사양 회의", StartsAt = "09:30", EndsAt = "10:30", Category = WorkCategory.Meeting });
        store.Save(new PlannerAppointment { Day = dayKey, Title = "가상 사내 도면 검토", StartsAt = "10:00", EndsAt = "11:00", Category = WorkCategory.Meeting });
        var layout = prefs.Size.Copy();
        layout.Audience = CalendarAudience.All;
        layout.WeatherMode = "home";
        prefs.Apply(layout);
        var now = DateTimeOffset.UtcNow;
        var quote = Path.Combine(root, "exchange.json");
        LocalFile.Write(quote, new ExchangeQuote { Provider="Wise", DongPerWon=20, AsOfUnix=now.ToUnixTimeSeconds() });
        var offline = new TestHttp { Reply = (req, body) => Response("{}", HttpStatusCode.ServiceUnavailable) };
        var city = WeatherCity.Find(layout.HomeCity);
        var directory = Path.Combine(root, "board-weather");
        var hour = now.ToUnixTimeSeconds()/3600*3600;
        LocalFile.Write(Path.Combine(directory,city.Id+".json"), new CityForecast { City=city.Id, Issued=hour, NextCheck=hour+10800,
            Hours=Enumerable.Range(0,6).Select(i=>new WeatherHour {At=hour+i*3600, Celsius=24, RainMm=i==2?1.5m:0m}).ToArray() });
        using(var fx=new ExchangeRateFeed(quote,offline))
        using(var weather=new WeatherForecasts(directory))
        using(var ai=new AiAssistant(Path.Combine(root,"calendar-ai.dat")))
        using(var board=new DashboardView(cloud,store,prefs,new PlannerEditor(store,prefs),new FolderArchive(Path.Combine(root,"files")),
            fx,delegate{},delegate{},delegate{},ai:ai,weather:weather,weatherSettings:delegate{}))
        {
            var window=new Window {Content=board,Width=1280,Height=800,Background=Ui.Surface};
            WindowProbe.Isolate(window);
            window.Show();
            WindowProbe.Idle();
            var calendar=WindowProbe.All<CalendarView>(board).Single();
            calendar.SetDate(fixtureDay,true);
            var workCell = WindowProbe.All<Border>(calendar).Single(b => AutomationProperties.GetName(b) == dayKey);
            var conflictMarker = WindowProbe.All<TextBlock>(workCell).SingleOrDefault(t => t.IsVisible && t.Text == "겹침");
            var sharedTime = CalendarVisibility.Overlaps(store.Events, workday);
            Console.WriteLine("Meeting conflict on " + dayKey + ": " + String.Join(", ", sharedTime) + ", month marker = " + (conflictMarker != null));
            Check(sharedTime.SequenceEqual(new[] { "10:00–10:30" }) && conflictMarker != null,
                "overlapping customer and internal meetings show their shared half hour and a warning in the calendar cell before opening it");
            Check(AutomationProperties.GetHelpText(workCell).Contains("10:00–10:30") && ((string)conflictMarker.ToolTip).Contains("10:00–10:30"),
                "the month marker exposes the overlap times on hover and to a screen reader");
            WindowProbe.Snap(window,root,"바탕화면 달력");
            Check(calendar.EntriesOn(fixtureDay).Any(e=>e.Title=="가족 저녁 예약"),"desktop calendar displays the family entry in All");
            var work=prefs.Size.Copy();
            work.Audience=CalendarAudience.Work;
            prefs.Apply(work);
            WindowProbe.Idle();
            Check(calendar.EntriesOn(fixtureDay).Any(e=>e.IsBusyPlaceholder) && !calendar.EntriesOn(fixtureDay).Any(e=>e.Title=="가족 저녁 예약"),
                "changing the desktop view immediately masks personal detail");
            SelectDateCell(calendar, workday);
            var visibleText = WindowProbe.All<TextBlock>(board).Where(t => t.IsVisible).Select(t => t.Text).ToArray();
            Check(calendar.SelectedDay == workday && visibleText.Contains("10:00–10:30  ·  일정 겹침") &&
                visibleText.Contains("09:30–10:30  가상 고객 사양 회의") && visibleText.Contains("10:00–11:00  가상 사내 도면 검토"),
                "opening the flagged cell shows the exact overlap and the full time range of each meeting");
            WindowProbe.Snap(window, root, "회의 시간 겹침");
            var life=prefs.Size.Copy();
            life.Audience=CalendarAudience.Life;
            prefs.Apply(life);
            WindowProbe.Idle();
            workCell = WindowProbe.All<Border>(calendar).Single(b => AutomationProperties.GetName(b) == dayKey);
            SelectDateCell(calendar, workday);
            Check(!WindowProbe.All<TextBlock>(workCell).Any(t => t.Text == "겹침") &&
                !WindowProbe.All<TextBlock>(board).Any(t => t.IsVisible && t.Text.Contains("10:00–10:30")),
                "life view hides a work-only clash from the desktop cell and the open detail panel");
            SelectDateCell(calendar, fixtureDay);
            Check(WindowProbe.All<TextBlock>(board).Any(t=>t.IsVisible && t.Text.Contains("19:00  ·  일정 겹침")) &&
                !WindowProbe.All<Button>(board).Any(b=>b.IsVisible && Equals(b.Content,"이력 폴더 열기")), "daily detail flags the family conflict and keeps work archives out of life view");
            WindowProbe.Snap(window,root,"생활 일정");
            window.Close();
        }
    }

    private static void SelectDateCell(CalendarView calendar, DateTime date)
    {
        var cell = WindowProbe.All<Border>(calendar).Single(b => AutomationProperties.GetName(b) == PlannerStore.DayKey(date));
        cell.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(cell), 0, Key.Space)
            { RoutedEvent = Keyboard.KeyDownEvent });
        WindowProbe.Idle();
    }

    private static void WeekPreview(string root)
    {
        var monday = new DateTime(2026, 12, 7);
        var path = Path.Combine(root, "week-preview.json");
        var tasks = Enumerable.Range(1, 61).Select(i => new PlannerTask { Id = "qa-" + i, Title = "가상 조치 " + i }).ToArray();
        File.WriteAllText(path, CloudJson.Write(new PlannerDocument { Appointments = new PlannerAppointment[0], Tasks = tasks }));
        var store = new PlannerStore(path);
        var events = new[] {
            new CalendarEntry { Title = "야간 인수인계", Start = monday.AddHours(-1), End = monday.AddHours(1) },
            new CalendarEntry { Title = "지난주 종료", Start = monday.AddHours(-2), End = monday },
            new CalendarEntry { Title = "주간 점검", AllDay = true, Start = monday.AddDays(-2), End = monday.AddDays(2) },
            new CalendarEntry { Title = "가족 약속", Start = monday.AddHours(-1), End = monday.AddHours(2), Activity = DesignActivity.Family }
        };
        var text = AssistantContext.Build(store, monday, AssistantScope.ThisWeek | AssistantScope.OpenTasks, events);
        Check(text.Contains("12/7(월) 00:00~01:00 · 이전 주부터 계속 야간 인수인계") && !text.Contains("지난주 종료") && !text.Contains("가족 약속"),
            "weekly AI context includes only the shared portion of the overnight shift and respects the midnight boundary and audience");
        Check(text.Contains("12/7(월)~12/8(화) 종일") && text.Contains("미완료 할 일 (61건 중 60건 포함)") &&
            text.Split('\n').Count(line => line.StartsWith("- 가상 조치 ")) == 60, "AI preview reports how many tasks are included and clips all-day spans to the selected week");
    }

    private static void ReviewRetry(string root)
    {
        var attempts = 0;
        var server = new TestHttp { Reply = (request, body) => ++attempts == 1
            ? Response("{}", HttpStatusCode.ServiceUnavailable) : Response("{\"content\":[{\"type\":\"text\",\"text\":\"가상 응답\"}]}") };
        using (var ai = new AiAssistant(Path.Combine(root, "review-retry.dat"), server))
        {
            var options = ai.Options.Copy();
            options.ClaudeKey = "fixture-claude";
            ai.Save(options);
            var chat = new AiAnswerWindow(ai, QueryMode.Claude);
            WindowProbe.Isolate(chat);
            chat.Show();
            WindowProbe.Idle();
            var review = WindowProbe.All<RadioButton>(chat).Single(b => Equals(b.Content, "문서 검토"));
            var conversation = WindowProbe.All<RadioButton>(chat).Single(b => Equals(b.Content, "대화"));
            review.IsChecked = true;
            var document = WindowProbe.Named<TextBox>(chat, "현지 팀 문서 내용");
            var question = WindowProbe.Named<TextBox>(chat, "AI에 보낼 질문");
            document.Text = "가상 도면 R03 인계";
            chat.Submit(QueryMode.Claude, "변경점 정리");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(attempts == 1 && document.Text == "가상 도면 R03 인계" && question.Text == "변경점 정리",
                "a failed document review retains both the pasted drawing note and the question for retry");
            WindowProbe.Snap(chat, root, "문서 검토 재시도");
            chat.Submit(QueryMode.Claude, question.Text);
            conversation.IsChecked = true;
            WindowProbe.Idle();
            Check(attempts == 1 && !WindowProbe.All<Button>(chat).Any(b => b.IsVisible && AutomationProperties.GetName(b) == "미리보기 확인 후 보내기"),
                "switching out of a document preview returns to the draft without submitting it");
            review.IsChecked = true;
            chat.Submit(QueryMode.Claude, question.Text);
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(attempts == 2 && server.Bodies.Count == 2 && server.Bodies.All(b => b.Contains("가상 도면 R03 인계") && b.Contains("변경점 정리")) &&
                question.Text == "" && document.Text == "",
                "retry sends the original drawing review once and clears the fields after success");
            conversation.IsChecked = true;
            chat.Submit(QueryMode.Claude, "이어 묻기");
            Check(WindowProbe.All<TextBlock>(chat).Any(t => t.IsVisible && t.Text == "이전 대화 2건") &&
                WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("가상 도면 R03 인계"),
                "follow-up scope and preview both disclose the earlier drawing conversation");
            WindowProbe.Click(chat, "취소");
            review.IsChecked = true;
            document.Text = "가상 배선표";
            server.Pending = new TaskCompletionSource<HttpResponseMessage>();
            chat.Submit(QueryMode.Claude, "첫 검토");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            document.Text = "다음 도면";
            question.Text = "다음 질문";
            server.Pending.SetResult(Response("{\"content\":[{\"type\":\"text\",\"text\":\"가상 완료\"}]}"));
            WindowProbe.Idle();
            Check(document.Text == "다음 도면" && question.Text == "다음 질문" && server.Bodies.Last().Contains("가상 배선표"),
                "finishing a slow request preserves the new draft typed during the reply");
            server.Pending = new TaskCompletionSource<HttpResponseMessage>();
            chat.Submit(QueryMode.Claude, question.Text);
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            WindowProbe.Click(chat, "중단");
            Check(server.Pending.Task.IsCanceled && document.Text == "다음 도면" && question.Text == "다음 질문",
                "cancelling in flight keeps the document and question ready to retry");
            chat.Close();
        }
    }

    private static void ScopedPreview(string root)
    {
        var planner = new PlannerStore(Path.Combine(root, "scope-planner.json"));
        planner.AddQuickAppointment(DateTime.Today, "09:30 가상 설계 검토");
        planner.AddQuickAppointment(DateTime.Today, "[가족] 19:00 가상 가족 식사");
        var server = new TestHttp { Reply = (request, body) =>
            Response("{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"가상 응답\"}]}]}") };
        var sent = server.Bodies;
        using (var ai = new AiAssistant(Path.Combine(root, "scoped-question.dat"), server))
        {
            var options = ai.Options.Copy();
            options.OpenAIKey = "fixture-gpt";
            options.OpenAIModel = "site-review";
            ai.Save(options);
            ai.Planner = planner;
            var chat = new AiAnswerWindow(ai, QueryMode.GPT);
            WindowProbe.Isolate(chat);
            chat.Show();
            WindowProbe.Idle();
            chat.Submit(QueryMode.GPT, "일반 질문");
            Check(sent.Count == 0 && WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text == "일반 질문", "GPT previews the first plain question");
            WindowProbe.Click(chat, "취소");
            options = ai.Options.Copy();
            options.SetSkipPreview(QueryMode.GPT, true);
            ai.Save(options);
            var scope = WindowProbe.Named<CheckBox>(chat, "이번 주 일정 포함");
            scope.IsChecked = true;
            chat.Submit(QueryMode.GPT, "일정 정리");
            var preview = WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text;
            Check(WindowProbe.All<TextBlock>(chat).Any(t => t.IsVisible && t.Text == "이번 주"),
                "the visible scope matches the weekly calendar in the outgoing preview");
            Check(sent.Count == 0 && preview.Contains("가상 설계 검토") && !preview.Contains("가상 가족 식사") &&
                WindowProbe.All<TextBlock>(chat).Any(t => t.IsVisible && t.Text.Contains("OpenAI") && t.Text.Contains("site-review")),
                "GPT previews selected work data and recipient even when plain questions skip preview");
            WindowProbe.Snap(chat, root, "일정 자료 전송 전 확인");
            WindowProbe.Click(chat, "취소");
            Check(sent.Count == 0, "cancelling the preview sends no AI request");
            scope.IsChecked = false;
            chat.Submit(QueryMode.GPT, "단순 질문");
            WindowProbe.Idle();
            Check(sent.Count == 1 && sent[0].Contains("단순 질문") && !sent[0].Contains("가상 설계 검토"), "an opted-in plain question sends only its own text");
            WindowProbe.All<RadioButton>(chat).Single(b => Equals(b.Content, "문서 검토")).IsChecked = true;
            WindowProbe.Idle();
            WindowProbe.Named<TextBox>(chat, "현지 팀 문서 내용").Text = "가상 도면 NXTEST-R02";
            chat.Submit(QueryMode.GPT, "도면 검토");
            Check(sent.Count == 1 && WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("NXTEST-R02"), "document review always previews its actual content");
            options = ai.Options.Copy();
            options.OpenAIModel = "new-alias";
            ai.Save(options);
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(sent.Count == 1 && WindowProbe.All<TextBlock>(chat).Any(t => t.IsVisible && t.Text.Contains("new-alias")), "a different model must be shown before it receives a pending document");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(sent.Count == 2 && sent.Last().Contains("NXTEST-R02"), "confirmation sends the document once to the chosen GPT endpoint");
            WindowProbe.All<RadioButton>(chat).Single(b => Equals(b.Content, "대화")).IsChecked = true;
            chat.Submit(QueryMode.GPT, "이어 묻기");
            Check(sent.Count == 2 && WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("NXTEST-R02"), "history containing a document gets another preview on a follow-up");
            chat.Close();
        }
    }

    private static void RetiredService(string root)
    {
        foreach (var prior in new[] { "Ollama", "2", "GPT", "3", "Gemini", "4", "Claude", "Google" })
        {
            var file = Path.Combine(root, "pre-upgrade-" + prior + ".dat");
            var json = CloudJson.Write(new { PreferredService = prior, LocalModel = "private-fixture", SkipOllamaPreview = true,
                ClaudeKey = "legacy-claude", OpenAIKey = "legacy-gpt", GeminiKey = "legacy-gemini", OpenAIModel = "chosen-model", SkipGeminiPreview = true });
            var encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(json), null, DataProtectionScope.CurrentUser);
            File.WriteAllText(file, CloudJson.Write(Convert.ToBase64String(encrypted)));
            var before = File.ReadAllBytes(file);
            var server = new TestHttp();
            using (var ai = new AiAssistant(file, server))
            {
                var retired = prior == "Ollama" || prior == "2";
                var expected = retired ? QueryMode.WorkSearch : (QueryMode)Enum.Parse(typeof(QueryMode), prior);
                Check(ai.SettingsProblem == null && ai.Mode == expected && ai.Options.PreferredService == expected.ToString() &&
                    ai.Options.ClaudeKey == "legacy-claude" && ai.Options.OpenAIKey == "legacy-gpt" && ai.Options.GeminiKey == "legacy-gemini" &&
                    ai.Options.OpenAIModel == "chosen-model" && ai.Options.SkipGeminiPreview && !ai.Options.SkipOpenAIPreview &&
                    before.SequenceEqual(File.ReadAllBytes(file)) && server.Bodies.Count == 0,
                    "old selection " + prior + " resolves without changing credentials or making a request");
                if (!retired) continue;
                string searched = null;
                var window = new Window { Content = new QueryBar(ai, text => searched = text) };
                WindowProbe.Isolate(window);
                window.Show();
                WindowProbe.Idle();
                var box = WindowProbe.Named<TextBox>(window, "내 업무 검색");
                box.Text = "도면 R02";
                box.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(box), 0, Key.Enter) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
                WindowProbe.Idle();
                var button = WindowProbe.Named<Button>(window, "검색 서비스 선택");
                WindowProbe.Click(window, "검색 서비스 선택");
                var items = button.ContextMenu.Items.OfType<MenuItem>().ToArray();
                Check(searched == "도면 R02" && server.Bodies.Count == 0 && button.ContextMenu.IsOpen &&
                    items.Select(item => (string)item.Header).SequenceEqual(new[] { "내 업무 통합 검색", "Google 검색", "Claude에 질문", "GPT에 질문", "Gemini에 질문", "AI 비서 창 열기", "AI 연결 설정…" }),
                    "the migrated desktop search handles Enter on-device and offers exactly the supported destinations");
                var gpt = items.Single(item => Equals(item.Header, "GPT에 질문"));
                gpt.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                button.ContextMenu.IsOpen = false;
                WindowProbe.Idle();
                Check(ai.Mode == QueryMode.GPT && WindowProbe.Named<TextBox>(window, "GPT 질문").IsVisible && server.Bodies.Count == 0,
                    "explicitly choosing GPT changes the search bar without submitting the previous input");
                window.Close();
            }
            using (var reopened = new AiAssistant(file))
                Check(reopened.Mode == QueryMode.GPT && reopened.Options.OpenAIKey == "legacy-gpt", "first explicit choice after migration survives a restart");
        }
    }

    private static void Questions(string root, PlannerStore store)
    {
        var remote = new TestHttp();
        const string gpt = "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"GPT fixture\"}]}]}";
        const string gemini = "{\"candidates\":[{\"finishReason\":\"MAX_TOKENS\",\"content\":{\"parts\":[{\"thought\":true,\"text\":\"not for display\"},{\"text\":\"Gemini fixture\"}]}}]}";
        remote.Reply = delegate(HttpRequestMessage req, string body) {
            var uri = req.RequestUri;
            if (uri.Host == "api.openai.com")
            {
                Check(uri.AbsolutePath == "/v1/responses" && req.Headers.Authorization.Parameter == "dummy-gpt" && !req.Headers.Contains("x-goog-api-key") &&
                    body.Contains("\"store\":false") && !body.Contains("dummy-"), "GPT targets Responses with only its own key, and without server-side response storage");
                return Response(gpt);
            }
            if (uri.Host == "generativelanguage.googleapis.com")
            {
                Check(uri.AbsolutePath.EndsWith(":generateContent") && req.Headers.GetValues("x-goog-api-key").Single() == "dummy-gemini" && req.Headers.Authorization == null &&
                    !uri.Query.Contains("key") && !body.Contains("dummy-"), "Gemini uses its own header and per-model endpoint");
                return Response(gemini);
            }
            Check(uri.Host == "api.anthropic.com" && req.Headers.GetValues("x-api-key").Single() == "dummy-claude", "Claude uses only its own header");
            return Response("{\"content\":[{\"type\":\"text\",\"text\":\"Claude fixture\"}]}");
        };
        var file = Path.Combine(root, "questions.dat");
        using (var ai = new AiAssistant(file, remote))
        {
            ai.Planner = store;
            var settings = new AiSettingsWindow(ai, QueryMode.Claude);
            WindowProbe.Isolate(settings);
            settings.Show();
            WindowProbe.Idle();
            var service = WindowProbe.Named<ComboBox>(settings, "AI 서비스");
            Check(service.Items.Cast<string>().SequenceEqual(new[] { "Claude", "GPT · OpenAI", "Gemini · Google" }),
                "connection settings list exactly the three supported AI services");
            foreach (var mode in new[] { QueryMode.Claude, QueryMode.GPT, QueryMode.Gemini })
            {
                service.SelectedIndex = Array.IndexOf(AiProviders.Choices, mode);
                WindowProbe.Idle();
                WindowProbe.Named<PasswordBox>(settings, mode + " API 키").Password = "dummy-" + mode.ToString().ToLowerInvariant();
            }
            WindowProbe.Click(settings, "연결 정보 저장");
            Check(ai.Ready(QueryMode.Claude) && ai.Ready(QueryMode.GPT) && ai.Ready(QueryMode.Gemini) && !File.ReadAllText(file).Contains("dummy-"), "configuring multiple providers in one window preserves all encrypted credentials");
            var chat = new AiAnswerWindow(ai, QueryMode.GPT);
            WindowProbe.Isolate(chat);
            chat.Show();
            ai.Select(QueryMode.GPT);
            WindowProbe.Idle();
            var labels = WindowProbe.All<RadioButton>(chat).Where(b => b.IsVisible).Select(b => b.Content as string).ToArray();
            Check(labels.SequenceEqual(new[] { "Claude", "GPT", "Gemini", "대화", "문서 검토" }), "conversation shows three AI choices and both task modes");
            chat.Submit(QueryMode.GPT, "only-gpt-question");
            WindowProbe.Idle();
            Check(remote.Bodies.Count == 0 && WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text == "only-gpt-question", "plain question previews the exact prompt before sending");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "GPT fixture", "confirmed GPT answer renders in native conversation");
            chat.Submit(QueryMode.GPT, "gpt-pending");
            ai.Select(QueryMode.Gemini);
            WindowProbe.Idle();
            Check(remote.Bodies.Count == 1 && !WindowProbe.All<TextBox>(chat).Any(b => b.IsVisible && b.Text.Contains("only-gpt-question")), "provider change cancels pending send and hides the other conversation");
            chat.Submit(QueryMode.Gemini, "only-gemini-question");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "Gemini fixture" && !remote.Bodies.Last().Contains("only-gpt-question"), "Gemini displays answer text only and receives none of GPT's history");
            ai.Select(QueryMode.GPT);
            WindowProbe.Idle();
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "GPT fixture", "returning to a provider restores its own thread");
            chat.Submit(QueryMode.GPT, "follow-up");
            Check(WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("only-gpt-question") && !WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("only-gemini-question"), "follow-up preview displays the previous conversation for the selected provider");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(remote.Bodies.Last().Contains("GPT fixture") && !remote.Bodies.Last().Contains("only-gemini-question"), "follow-up request uses the same isolated provider history");
            chat.Close();
            Check(Await(ai.Query(QueryMode.Claude, "fixture", CancellationToken.None)) == "Claude fixture", "Claude remains available after switching between GPT and Gemini");
            Check(AiProviders.Parse(QueryMode.Gemini, gemini).Truncated, "Gemini token limit is surfaced to the user");
            remote.Reply = (req, body) => Response("{}", (HttpStatusCode)429);
            try { Await(ai.Query(QueryMode.GPT, "limited", CancellationToken.None)); throw new Exception("Rate limit ignored"); }
            catch (PlannerInputException) { Check(true, "provider rate limit is surfaced without sending to another service"); }
        }
        using (var reopened = new AiAssistant(file))
            Check(reopened.Ready(QueryMode.Gemini) && reopened.Options.OpenAIKey == "dummy-gpt" && reopened.Mode == QueryMode.GPT, "provider choice and credentials survive restart");
    }
}
