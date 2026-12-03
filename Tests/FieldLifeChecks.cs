using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using WorkCalendar;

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
                DesktopCalendar(root, prefs, store, cloud);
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
        Check(has("조치 완료 0 / 2") && has("회신 대기 0"), "received reply and drawing completion are counted separately");
        var done = WindowProbe.Named<CheckBox>(desk, "조치 완료 · " + drawing);
        done.IsChecked = true;
        done.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent)); WindowProbe.Idle();
        Check(store.Task(action.Id).Done && has("조치 완료 1 / 2"), "progress checkbox completes the same item shown in the task list");
        store.SetDone(follow.Id, true); WindowProbe.Idle();
        Check(has("조치 완료 2 / 2"), "open progress tab reacts to completion from another window");
        var reopened = new PlannerStore(path);
        Check(reopened.Meeting(meeting).ActionIds.Length == 2 && reopened.Task(action.Id).Done && reopened.Meeting(meeting).Answer.Contains("도착"), "project, answer and task status survive reopening");
        WindowProbe.Snap(desk, root, "업무 진척");

        store.AssignCrew("가상 린", "센서 배선 확인", day, "10:00", "12:00");
        string conflict = "";
        try { store.AssignCrew("가상 린", "시운전 검사", day, "11:00", "13:00"); }
        catch (PlannerInputException e) { conflict = e.Message; }
        Check(conflict.Contains("11:00–12:00") && conflict.Contains("센서 배선"), "same worker conflict identifies the actual overlapping hour and job");
        store.AssignCrew("가상 린", "인수인계", day, "12:00", "13:00");
        store.AssignCrew("가상 준", "패널 점검", day, "11:00", "13:00");
        Check(store.Events.Count(e => !String.IsNullOrEmpty(e.Worker)) == 3, "adjacent shifts and simultaneous work by another person are allowed");
        desk.Open("현장 인원", day); WindowProbe.Snap(desk, root, "현장 인원");
        desk.Open("자료 이력", day); WindowProbe.Snap(desk, root, "자료 이력"); desk.Close();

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
        var prefsLife = prefs.Size.Copy(); prefsLife.Audience = CalendarAudience.Life; prefs.Apply(prefsLife); prefs.Save();
        var editor = new PlannerEditor(store, prefs);
        editor.Appointment(day); WindowProbe.Idle();
        var eventForm = Application.Current.Windows.Cast<Window>().First(w => w.Title == "일정 추가");
        Check(WindowProbe.All<ComboBox>(eventForm).Any(c => Equals(c.SelectedValue, DesignActivity.Family)), "full editor defaults to family when opened from life view");
        var when = WindowProbe.All<DatePicker>(eventForm).First(p => p.IsEnabled);
        var dateText = (System.Windows.Controls.Primitives.DatePickerTextBox)when.Template.FindName("PART_TextBox", when);
        Check(dateText.Text.Length > 0 && Equals(dateText.Foreground, when.Foreground), "date text inherits the input foreground and shows its selected value");
        var calendarButton = (Button)when.Template.FindName("PART_Button", when);
        calendarButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WindowProbe.Idle();
        Check(when.IsDropDownOpen, "date icon opens the built-in calendar picker");
        when.IsDropDownOpen = false;
        WindowProbe.Snap(eventForm, root, "일정 편집"); eventForm.Close();
        editor.Task(); WindowProbe.Idle();
        var taskForm = Application.Current.Windows.Cast<Window>().First(w => w.Title == "할 일 추가");
        WindowProbe.Snap(taskForm, root, "할 일 편집"); taskForm.Close();
    }

    private sealed class TestHttp : HttpMessageHandler
    {
        internal Func<HttpRequestMessage, string, HttpResponseMessage> Reply;
        internal readonly List<string> Bodies = new List<string>();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync();
            Bodies.Add(body);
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
        WindowProbe.Isolate(window); window.Show(); WindowProbe.Idle();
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
        WindowProbe.Snap(window, root, "출장 날씨"); window.Close();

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
            var res = Response(json); res.Content.Headers.LastModified = instant.AddHours(-1);
            res.Content.Headers.Expires = instant.AddHours(1); return res;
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

    private static void DesktopCalendar(string root, DesktopPreferences prefs, PlannerStore store, CloudLibrary cloud)
    {
        var fixtureDay = new DateTime(2026, 12, 7);
        var layout = prefs.Size.Copy();
        layout.Audience = CalendarAudience.All; layout.WeatherMode = "home"; prefs.Apply(layout);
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
            WindowProbe.Isolate(window);window.Show();WindowProbe.Idle();
            var calendar=WindowProbe.All<CalendarView>(board).Single();
            calendar.SetDate(fixtureDay,true);
            WindowProbe.Snap(window,root,"바탕화면 달력");
            Check(calendar.EntriesOn(fixtureDay).Any(e=>e.Title=="가족 저녁 예약"),"desktop calendar displays the family entry in All");
            var work=prefs.Size.Copy();work.Audience=CalendarAudience.Work;prefs.Apply(work);WindowProbe.Idle();
            Check(calendar.EntriesOn(fixtureDay).Any(e=>e.IsBusyPlaceholder) && !calendar.EntriesOn(fixtureDay).Any(e=>e.Title=="가족 저녁 예약"),
                "changing the desktop view immediately masks personal detail");
            var life=prefs.Size.Copy();life.Audience=CalendarAudience.Life;prefs.Apply(life);WindowProbe.Idle();
            calendar.DaySelected(fixtureDay);WindowProbe.Idle();
            Check(WindowProbe.All<TextBlock>(board).Any(t=>t.IsVisible && t.Text.Contains("19:00  ·  일정 겹침")) &&
                !WindowProbe.All<Button>(board).Any(b=>b.IsVisible && Equals(b.Content,"이력 폴더 열기")), "daily detail flags the family conflict and keeps work archives out of life view");
            WindowProbe.Snap(window,root,"생활 일정"); window.Close();
        }
    }

    private static void Questions(string root, PlannerStore store)
    {
        var remote = new TestHttp();
        var local = new TestHttp();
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
        local.Reply = delegate(HttpRequestMessage req, string body) {
            Check(req.RequestUri.IsLoopback && req.Headers.Authorization == null && !req.Headers.Contains("x-api-key"), "Ollama stays on loopback and receives no cloud credential");
            return Response("{\"message\":{\"content\":\"Ollama fixture\"}}");
        };
        var file = Path.Combine(root, "questions.dat");
        using (var ai = new AiAssistant(file, remote, local))
        {
            ai.Planner = store;
            var settings = new AiSettingsWindow(ai, QueryMode.Claude);
            WindowProbe.Isolate(settings); settings.Show(); WindowProbe.Idle();
            var service = WindowProbe.Named<ComboBox>(settings, "AI 서비스");
            foreach (var mode in new[] { QueryMode.Claude, QueryMode.GPT, QueryMode.Gemini })
            {
                service.SelectedIndex = Array.IndexOf(AiProviders.Choices, mode); WindowProbe.Idle();
                WindowProbe.Named<PasswordBox>(settings, mode + " API 키").Password = "dummy-" + mode.ToString().ToLowerInvariant();
            }
            WindowProbe.Click(settings, "연결 정보 저장");
            Check(ai.Ready(QueryMode.Claude) && ai.Ready(QueryMode.GPT) && ai.Ready(QueryMode.Gemini) && !File.ReadAllText(file).Contains("dummy-"), "configuring multiple providers in one window preserves all encrypted credentials");
            var opts = ai.Options.Copy(); opts.LocalModel = "dummy-local"; ai.Save(opts);
            var chat = new AiAnswerWindow(ai, QueryMode.GPT);
            WindowProbe.Isolate(chat); chat.Show(); ai.Select(QueryMode.GPT); WindowProbe.Idle();
            chat.Submit(QueryMode.GPT, "only-gpt-question"); WindowProbe.Idle();
            Check(remote.Bodies.Count == 0 && WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text == "only-gpt-question", "plain question previews the exact prompt before sending");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "GPT fixture", "confirmed GPT answer renders in native conversation");
            chat.Submit(QueryMode.GPT, "gpt-pending");
            ai.Select(QueryMode.Gemini); WindowProbe.Idle();
            Check(remote.Bodies.Count == 1 && !WindowProbe.All<TextBox>(chat).Any(b => b.IsVisible && b.Text.Contains("only-gpt-question")), "provider change cancels pending send and hides the other conversation");
            chat.Submit(QueryMode.Gemini, "only-gemini-question");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "Gemini fixture" && !remote.Bodies.Last().Contains("only-gpt-question"), "Gemini displays answer text only and receives none of GPT's history");
            ai.Select(QueryMode.GPT); WindowProbe.Idle();
            Check(WindowProbe.Named<TextBox>(chat, "AI 답변").Text == "GPT fixture", "returning to a provider restores its own thread");
            chat.Submit(QueryMode.GPT, "follow-up");
            Check(WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("only-gpt-question") && !WindowProbe.Named<TextBox>(chat, "전송 미리보기").Text.Contains("only-gemini-question"), "follow-up preview displays the previous conversation for the selected provider");
            WindowProbe.Click(chat, "미리보기 확인 후 보내기");
            Check(remote.Bodies.Last().Contains("GPT fixture") && !remote.Bodies.Last().Contains("only-gemini-question"), "follow-up request uses the same isolated provider history");
            chat.Close();
            Check(Await(ai.Query(QueryMode.Claude, "fixture", CancellationToken.None)) == "Claude fixture" &&
                Await(ai.Query(QueryMode.Ollama, "fixture", CancellationToken.None)) == "Ollama fixture", "other configured providers remain available");
            Check(AiProviders.Parse(QueryMode.Gemini, gemini).Truncated, "Gemini token limit is surfaced to the user");
            remote.Reply = (req, body) => Response("{}", (HttpStatusCode)429);
            try { Await(ai.Query(QueryMode.GPT, "limited", CancellationToken.None)); throw new Exception("Rate limit ignored"); }
            catch (PlannerInputException) { Check(true, "provider rate limit is surfaced without sending to another service"); }
        }
        using (var reopened = new AiAssistant(file))
            Check(reopened.Ready(QueryMode.Gemini) && reopened.Options.OpenAIKey == "dummy-gpt" && reopened.Mode == QueryMode.GPT, "provider choice and credentials survive restart");
    }
}
