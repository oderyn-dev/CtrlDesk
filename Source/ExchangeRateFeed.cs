using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace WorkCalendar
{
    public sealed class ExchangeQuote
    {
        public decimal DongPerWon { get; set; }
        public long AsOfUnix { get; set; }
        public string Provider { get; set; }
        internal bool IsWise { get { return Provider == "Wise"; } }

        private static readonly Regex Money = new Regex(
            @"^(?<amount>(?:[0-9]{1,3}(?:,[0-9]{3})+|[0-9]+)(?:\.[0-9]+)?)\s*(?<unit>동|원|VND|KRW|₫|₩)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal bool Valid(long now)
        {
            return DongPerWon >= 0.0001m && DongPerWon <= 1000000m && AsOfUnix >= 946684800 &&
                AsOfUnix <= now + 120 && (IsWise || String.IsNullOrEmpty(Provider));
        }

        internal string ConvertAmount(string input, bool? fromWon = null)
        {
            var match = Money.Match((input ?? "").Trim().Normalize(NormalizationForm.FormKC));
            decimal amount;
            if (!match.Success || !Decimal.TryParse(match.Groups["amount"].Value, NumberStyles.Number,
                CultureInfo.InvariantCulture, out amount))
                throw new PlannerInputException("금액을 숫자로 입력하세요.");
            var unit = match.Groups["unit"].Value.ToUpperInvariant();
            var wonUnit = unit == "원" || unit == "KRW" || unit == "₩";
            if (fromWon.HasValue && unit.Length > 0 && wonUnit != fromWon.Value)
                throw new PlannerInputException(fromWon.Value ? "원화 금액을 입력하세요." : "베트남 동 금액을 입력하세요.");
            var won = fromWon ?? wonUnit;
            try
            {
                var result = won ? amount * DongPerWon : amount / DongPerWon;
                return amount.ToString("#,0.##", CultureInfo.InvariantCulture) + (won ? "원" : "동") + " ≈ " +
                    Decimal.Round(result, 0, MidpointRounding.AwayFromZero).ToString("#,0", CultureInfo.InvariantCulture) +
                    (won ? "동" : "원");
            }
            catch (OverflowException) { throw new PlannerInputException("환산할 금액이 너무 커요."); }
        }
    }

    internal sealed class ExchangeRateFeed : IDisposable
    {
        private sealed class Response
        {
            public string source { get; set; }
            public string target { get; set; }
            public decimal value { get; set; }
            public long time { get; set; }
        }

        private readonly string path;
        private readonly HttpClient http;
        private readonly DispatcherTimer timer;
        private long nextAttempt;
        private long lastAttempt;
        private long retryAfter;
        private int failures;
        private bool busy, disposed;
        internal ExchangeQuote Quote { get; private set; }
        internal bool Failed { get; private set; }
        internal long CheckedUnix { get; private set; }
        internal bool CanRetry { get { return Failed && !busy && Now() >= retryAfter && Now() - lastAttempt >= 15; } }
        internal event EventHandler Changed;
        internal event EventHandler AmountChanged;
        internal string Amount { get; private set; }

        internal void SetAmount(string value)
        {
            if (String.Equals(Amount ?? "", value ?? "", StringComparison.Ordinal)) return;
            Amount = value;
            var changed = AmountChanged;
            if (changed != null) changed(this, EventArgs.Empty);
        }

        internal ExchangeRateFeed(string path, HttpMessageHandler handler = null)
        {
            this.path = path;
            http = handler == null ? new HttpClient() : new HttpClient(handler);
            http.Timeout = TimeSpan.FromSeconds(12);
            http.MaxResponseContentBufferSize = 128 * 1024;
            timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            timer.Tick += OnTick;
            try
            {
                if (!File.Exists(path)) return;
                var saved = CloudJson.Read<ExchangeQuote>(File.ReadAllText(path, Encoding.UTF8));
                if (saved != null && saved.Valid(Now()))
                {
                    Quote = saved;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (FormatException) { }
            catch (OverflowException) { }
        }

        private static long Now() { return DateTimeOffset.UtcNow.ToUnixTimeSeconds(); }

        internal void Start()
        {
            timer.Start();
            OnTick(null, EventArgs.Empty);
        }

        private async void OnTick(object sender, EventArgs args)
        {
            if (Failed && Now() < nextAttempt) Notify();
            else await Refresh(false);
        }

        internal async Task Refresh(bool retry)
        {
            var now = Now();
            if (disposed || busy || (now < nextAttempt && !(retry && CanRetry))) return;
            busy = true;
            lastAttempt = now;
            if (Failed) Notify();
            try
            {
                string json;
                using (var response = await http.GetAsync("https://wise.com/rates/live?source=VND&target=KRW"))
                {
                    if ((int)response.StatusCode == 429 || response.Headers.RetryAfter != null)
                    {
                        var wait = response.Headers.RetryAfter;
                        retryAfter = wait != null && wait.Date.HasValue ? wait.Date.Value.ToUnixTimeSeconds() :
                            Now() + (wait != null && wait.Delta.HasValue ? (long)wait.Delta.Value.TotalSeconds : 300);
                    }
                    response.EnsureSuccessStatusCode();
                    json = await response.Content.ReadAsStringAsync();
                }
                if (disposed) return;
                var data = CloudJson.Read<Response>(json);
                if (data == null || data.source != "VND" || data.target != "KRW" || data.value <= 0) throw new InvalidDataException();
                var quote = new ExchangeQuote { Provider = "Wise", DongPerWon = 1m / data.value, AsOfUnix = data.time / 1000 };
                if (!quote.Valid(Now()) || (Quote != null && Quote.IsWise && Quote.AsOfUnix > quote.AsOfUnix))
                    throw new InvalidDataException();
                var changed = Quote == null || !Quote.IsWise || Quote.AsOfUnix != quote.AsOfUnix || Quote.DongPerWon != quote.DongPerWon;
                Quote = quote;
                CheckedUnix = Now();
                nextAttempt = lastAttempt + 60;
                retryAfter = 0;
                failures = 0;
                Failed = false;
                if (changed)
                {
                    try { LocalFile.Write(path, quote); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch (Exception ex)
            {
                if (!(ex is HttpRequestException || ex is OperationCanceledException || ex is IOException ||
                    ex is InvalidDataException || ex is ArgumentException || ex is InvalidOperationException ||
                    ex is FormatException || ex is OverflowException)) throw;
                Failed = true;
                failures = Math.Min(5, failures + 1);
                nextAttempt = Math.Max(retryAfter, Now() + Math.Min(900, 60 * (1 << (failures - 1))));
            }
            finally
            {
                busy = false;
                Notify();
            }
        }

        private void Notify()
        {
            var changed = Changed;
            if (!disposed && changed != null) changed(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            disposed = true;
            timer.Stop();
            timer.Tick -= OnTick;
            http.Dispose();
        }
    }
}
