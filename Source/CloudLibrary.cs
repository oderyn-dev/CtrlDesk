using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace WorkCalendar
{
    internal sealed class CloudLibrary : IDisposable
    {
        private readonly string path;
        private readonly HttpClient http;
        private readonly DesktopOAuth oauth;
        private readonly CloudApi api;
        private readonly DispatcherTimer timer;
        private bool disposed;
        private DateTime visibleMonth = DateTime.Today;
        private DateTime googleFrom, googleUntil;
        private CalendarEntry[] googleEntries = new CalendarEntry[0];
        internal readonly CalendarFeed Feed;
        internal readonly SubscriptionPolicy Policy;
        internal CalendarSource[] Sources { get; private set; }
        private CalendarSource[] googleSources = new CalendarSource[0];
        internal int DisclosureVersion { get; private set; }
        internal event Action DisclosureChanged;

        internal event EventHandler Changed;
        internal GoogleConnection Google { get; private set; }
        internal CalendarEntry[] Events { get; private set; }

        internal CloudLibrary(Dispatcher dispatcher, string dataDirectory = null)
        {
            path = Path.Combine(dataDirectory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WorkCalendar"), "google-account.dat");
            http = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            }) { Timeout = TimeSpan.FromSeconds(35) };
            oauth = new DesktopOAuth(http);
            api = new CloudApi(http);
            Google = Load();
            Feed = new CalendarFeed(http, Path.Combine(Path.GetDirectoryName(path), "ics-feed.dat"));
            Policy = new SubscriptionPolicy(Path.Combine(Path.GetDirectoryName(path), "calendar-sharing.json"));
            PublishEvents();
            Feed.Changed += OnFeedChanged;
            timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMinutes(15) };
            timer.Tick += async delegate { await Refresh(); };
        }

        internal void Start() { timer.Start(); }
        internal Task Refresh() { return Task.WhenAll(Operate(false), Feed.Configured ? (Task)Feed.Refresh() : Task.FromResult(0)); }
        internal Task Connect() { return Operate(true); }

        private void OnFeedChanged()
        {
            PublishEvents();
            NotifyChanged();
        }

        private void PublishEvents(bool policyChanged = false)
        {
            var feed = Feed.Source;
            var calendars = googleSources.Concat(feed == null ? new CalendarSource[0] : new[] { feed });
            Sources = calendars.GroupBy(c => c.Key, StringComparer.Ordinal).Select(g => g.First()).OrderBy(c => c.Name).ToArray();
            var updated = googleEntries.Concat(Feed.Entries).Select(Policy.Apply).ToArray();
            // A removed or tightened source also invalidates already composed calendar attachments.
            if (!policyChanged && Events != null)
            {
                var lookup = updated.Where(e => e.SubscriptionKey != null).ToDictionary(e => e.Id, StringComparer.Ordinal);
                policyChanged = Events.Any(old => {
                    if (old.SubscriptionKey == null) return false;
                    bool work = CalendarVisibility.Details(CalendarAudience.Work, old);
                    var shared = SubscriptionPolicy.ForAI(old);
                    if (!work && shared == null) return false;
                    CalendarEntry next;
                    if (!lookup.TryGetValue(old.Id, out next)) return true;
                    if (work && !CalendarVisibility.Details(CalendarAudience.Work, next)) return true;
                    if (shared == null) return false;
                    var updatedShare = SubscriptionPolicy.ForAI(next);
                    return updatedShare == null || shared.Title != updatedShare.Title || shared.Location != updatedShare.Location;
                });
            }
            Events = updated;
            if (policyChanged) { DisclosureVersion++; if (DisclosureChanged != null) DisclosureChanged(); }
        }

        internal void SetSubscription(string key, SubscriptionView view, CalendarAttachment attachment)
        {
            if (!Sources.Any(c => c.Key == key)) throw new PlannerInputException("연결된 달력을 다시 선택하세요.");
            Policy.Set(key, view, attachment); PublishEvents(true); NotifyChanged();
        }

        internal void SetEventExclusion(CalendarEntry entry, bool exclude)
        {
            if (!Events.Any(e => e.Id == entry.Id && e.SubscriptionKey != null && e.SubscriptionKey == entry.SubscriptionKey))
                throw new PlannerInputException("구독 일정이 바뀌었습니다. 달력에서 다시 열어 주세요.");
            Policy.Exclude(entry, exclude); PublishEvents(true); NotifyChanged();
        }

        internal void SetGoogleEntries(CalendarEntry[] events, CalendarSource[] sources)
        {
            googleEntries = events; googleSources = sources ?? new CalendarSource[0]; PublishEvents();
        }

        internal async void SetVisibleMonth(DateTime month)
        {
            visibleMonth = new DateTime(month.Year, month.Month, 1);
            await Feed.SetMonth(visibleMonth);
            if (!disposed && Google.Connected && !Google.Busy && !CoversVisibleMonth()) await Operate(false);
        }

        internal void ConfigureGoogle(string jsonPath)
        {
            if (Google.Busy) return;
            if (new FileInfo(jsonPath).Length > 128 * 1024)
                throw new CloudRequestException("Google OAuth 데스크톱 앱의 JSON 파일을 선택하세요.");
            GoogleClientFile data;
            try { data = CloudJson.Read<GoogleClientFile>(File.ReadAllText(jsonPath, Encoding.UTF8)); }
            catch (ArgumentException) { throw new CloudRequestException("Google OAuth 설정 JSON을 읽지 못했어요."); }
            catch (InvalidOperationException) { throw new CloudRequestException("Google OAuth 설정 JSON을 읽지 못했어요."); }
            if (data == null || data.installed == null || String.IsNullOrWhiteSpace(data.installed.client_id) ||
                !data.installed.client_id.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase))
                throw new CloudRequestException("Google Cloud의 ‘데스크톱 앱’ OAuth 클라이언트 JSON을 선택하세요.");
            var retain = Google.Credentials.ClientId == data.installed.client_id &&
                Google.Credentials.ClientSecret == data.installed.client_secret;
            Save(new CloudCredentials
            {
                ClientId = data.installed.client_id, ClientSecret = data.installed.client_secret,
                Session = retain ? Google.Credentials.Session : null
            });
            Google.Problem = null;
            if (!retain) ClearRecords();
            NotifyChanged();
        }

        internal void Disconnect()
        {
            if (Google.Busy) return;
            Save(new CloudCredentials { ClientId = Google.Credentials.ClientId, ClientSecret = Google.Credentials.ClientSecret });
            Google.Problem = null;
            ClearRecords();
            NotifyChanged();
        }

        private async Task Operate(bool signIn)
        {
            if (disposed || Google.Busy || (signIn ? !Google.Configured : !Google.Connected)) return;
            var operation = new CancellationTokenSource();
            Google.Operation = operation;
            Google.Stage = signIn ? "브라우저에서 로그인을 완료하세요." : "읽어오는 중…";
            Google.Problem = null;
            NotifyChanged();
            var loaded = false;
            try
            {
                if (signIn)
                {
                    var session = await oauth.SignIn(Google.Credentials, operation.Token);
                    operation.Token.ThrowIfCancellationRequested();
                    SaveSession(session);
                    ClearRecords();
                    Google.Stage = "읽어오는 중…";
                    NotifyChanged();
                }
                await LoadRecords(operation.Token);
                Google.SyncedAt = DateTime.Now;
                loaded = true;
            }
            catch (OperationCanceledException)
            {
                if (!operation.IsCancellationRequested) Google.Problem = "응답이 지연됐어요. 다시 시도하세요.";
            }
            catch (CloudRequestException e) { Google.Problem = e.Message; }
            catch (HttpRequestException) { Google.Problem = "네트워크 상태를 확인하고 다시 시도하세요."; }
            catch (IOException) { Google.Problem = "이 PC의 연결 설정을 읽거나 저장하지 못했어요."; }
            catch (UnauthorizedAccessException) { Google.Problem = "이 PC의 연결 설정에 액세스할 수 없어요."; }
            catch (CryptographicException) { Google.Problem = "이 PC의 연결 설정을 보호하지 못했어요."; }
            catch (Exception) { Google.Problem = "연결을 완료하지 못했어요. 등록 정보와 계정을 확인하세요."; }
            finally
            {
                Google.Stage = null;
                Google.Operation = null;
                operation.Dispose();
                NotifyChanged();
            }
            if (loaded && !CoversVisibleMonth()) await Operate(false);
        }

        private async Task LoadRecords(CancellationToken cancel)
        {
            var session = Google.Credentials.Session;
            if (session.ExpiresUtc.ToUniversalTime() <= DateTime.UtcNow.AddMinutes(2))
                session = await Renew(cancel);
            try
            {
                await Fetch(session.AccessToken, cancel);
                return;
            }
            catch (CloudRequestException e) { if (e.Status != HttpStatusCode.Unauthorized) throw; }
            session = await Renew(cancel);
            await Fetch(session.AccessToken, cancel);
        }

        private async Task<CloudSession> Renew(CancellationToken cancel)
        {
            var session = await oauth.Refresh(Google.Credentials, cancel);
            cancel.ThrowIfCancellationRequested();
            SaveSession(session);
            return session;
        }

        private async Task Fetch(string token, CancellationToken cancel)
        {
            var baseFrom = DateTime.Today.AddYears(-1);
            var baseUntil = DateTime.Today.AddYears(1).AddDays(1);
            var visibleFrom = visibleMonth.AddDays(-28);
            var visibleUntil = visibleMonth.AddMonths(1).AddDays(28);
            var from = visibleFrom < baseFrom ? visibleFrom : baseFrom;
            var until = visibleUntil > baseUntil ? visibleUntil : baseUntil;
            var result = await api.ReadGoogle(token, from, until, cancel);
            cancel.ThrowIfCancellationRequested();
            SetGoogleEntries(result, api.Sources);
            googleFrom = from;
            googleUntil = until;
        }

        internal bool HasGoogleRange(DateTime first, DateTime until)
        { return !Google.Connected || (googleFrom <= first.Date && googleUntil >= until); }

        private bool CoversVisibleMonth()
        {
            return googleFrom <= visibleMonth.AddDays(-28) && googleUntil >= visibleMonth.AddMonths(1).AddDays(28);
        }

        private void ClearRecords()
        {
            Google.SyncedAt = null;
            SetGoogleEntries(new CalendarEntry[0], new CalendarSource[0]);
            googleFrom = googleUntil = default(DateTime);
        }

        private void SaveSession(CloudSession session)
        {
            Save(new CloudCredentials
            {
                ClientId = Google.Credentials.ClientId, ClientSecret = Google.Credentials.ClientSecret, Session = session
            });
        }

        private GoogleConnection Load()
        {
            var state = new GoogleConnection();
            try
            {
                if (File.Exists(path))
                {
                    var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                    state.Credentials = CloudJson.Read<CloudCredentials>(Encoding.UTF8.GetString(bytes)) ?? new CloudCredentials();
                }
            }
            catch (Exception) { state.Problem = "저장된 Google 연결 설정을 열지 못했어요."; }
            return state;
        }

        private void Save(CloudCredentials credentials)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(CloudJson.Write(credentials)), null, DataProtectionScope.CurrentUser);
            var pending = path + ".new";
            File.WriteAllBytes(pending, bytes);
            if (File.Exists(path)) File.Replace(pending, path, null);
            else File.Move(pending, path);
            Google.Credentials = credentials;
        }

        private void NotifyChanged()
        {
            var changed = Changed;
            if (!disposed && changed != null) changed(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            disposed = true;
            timer.Stop();
            Feed.Changed -= OnFeedChanged;
            Feed.Stop();
            Google.Cancel();
            http.Dispose();
        }

        public sealed class GoogleClientFile { public GoogleClient installed { get; set; } }
        public sealed class GoogleClient
        {
            public string client_id { get; set; }
            public string client_secret { get; set; }
        }
    }

    internal sealed class GoogleConnection
    {
        internal CloudCredentials Credentials = new CloudCredentials();
        internal CancellationTokenSource Operation;
        internal string Stage;
        internal string Problem;
        internal DateTime? SyncedAt;
        internal bool Configured { get { return !String.IsNullOrWhiteSpace(Credentials.ClientId); } }
        internal bool Connected { get { return Configured && Credentials.Session != null &&
            !String.IsNullOrEmpty(Credentials.Session.AccessToken); } }
        internal bool Busy { get { return Operation != null; } }
        internal string Status
        {
            get
            {
                return Stage ?? Problem ?? (SyncedAt.HasValue ? "동기화 " + SyncedAt.Value.ToString("HH:mm") :
                    (Connected ? "연결됨" : (Configured ? "로그인 필요" : "연결 필요")));
            }
        }
        internal void Cancel() { if (Operation != null) Operation.Cancel(); }
    }
}
