using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class ExchangeRateCard : Border, IDisposable
    {
        private readonly ExchangeRateFeed feed;
        private readonly DesktopPreferences preferences;
        private readonly TextBlock price, inverse, date, converted, korea, vietnam, koreaNote;
        private long minute = -1;
        private readonly StackPanel conversion;
        private readonly InlineEntry input;
        private readonly Button retry, source, toggle;
        private readonly Button vnd, krw;
        private bool fromWon;

        internal ExchangeRateCard(ExchangeRateFeed feed, DesktopPreferences preferences = null)
        {
            this.feed = feed;
            this.preferences = preferences;
            BorderThickness = new Thickness(0, 1, 0, 0);
            BorderBrush = Ui.Line;
            Margin = new Thickness(0, 7, 0, 0);
            Padding = new Thickness(0, 6, 0, 0);
            var content = new StackPanel();
            Child = content;
            // Korea and Vietnam clocks side by side, above the rate.
            var clocks = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            clocks.ColumnDefinitions.Add(new ColumnDefinition());
            clocks.ColumnDefinitions.Add(new ColumnDefinition());
            korea = Ui.Text("", 20, Ui.Ink, true);
            vietnam = Ui.Text("", 20, Ui.Dim, true);
            koreaNote = Ui.Text("", 10, Ui.Faint);
            var left = new StackPanel();
            left.Children.Add(Ui.Text("한국 KST", 10, Ui.Dim));
            left.Children.Add(korea);
            left.Children.Add(koreaNote);
            var right = new StackPanel();
            right.Children.Add(Ui.Text("베트남", 10, Ui.Dim));
            right.Children.Add(vietnam);
            Grid.SetColumn(right, 1);
            clocks.Children.Add(left);
            clocks.Children.Add(right);
            content.Children.Add(clocks);
            content.Children.Add(new Border { Height = 1, Background = Ui.Line, Margin = new Thickness(0, 0, 0, 7) });
            var heading = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            toggle = Ui.Button("환산", delegate { ToggleConversion(); }, null, Ui.Accent);
            toggle.FontSize = 11;
            toggle.Padding = new Thickness(5, 2, 4, 2);
            AutomationProperties.SetName(toggle, "동·원 금액 환산");
            DockPanel.SetDock(toggle, Dock.Right);
            heading.Children.Add(toggle);
            var title = Ui.Text("환율 VND · KRW", 11, Ui.Dim, true);
            title.VerticalAlignment = VerticalAlignment.Center;
            heading.Children.Add(title);
            content.Children.Add(heading);
            price = Ui.Text("", 18, Ui.Ink, true);
            content.Children.Add(new Viewbox { Child=price, StretchDirection=StretchDirection.DownOnly,
                HorizontalAlignment=HorizontalAlignment.Left });
            inverse = Ui.Text("", 11, Ui.Dim);
            content.Children.Add(inverse);

            var meta = new WrapPanel { Margin = new Thickness(0, 3, 0, 0) };
            date = Ui.Text("", 10, Ui.Dim);
            date.Margin = new Thickness(0, 0, 7, 0);
            meta.Children.Add(date);
            source = Ui.Button("Wise ↗", delegate
            {
                var legacy = feed.Quote != null && !feed.Quote.IsWise;
                try { DesktopLink.Open(new Uri(legacy ? "https://www.exchangerate-api.com" : "https://wise.com/gb/currency-converter/vnd-to-krw-rate")); }
                catch (PlannerInputException e) { date.Text = e.Message; }
            }, null, Ui.Dim);
            source.FontSize = 10;
            source.Padding = new Thickness(0, 1, 0, 1);
            meta.Children.Add(source);
            content.Children.Add(meta);
            retry = Ui.Button("다시 조회", async delegate { await feed.Refresh(true); }, null, Ui.Accent);
            retry.HorizontalAlignment = HorizontalAlignment.Left;
            retry.FontSize = 11;
            retry.Padding = new Thickness(0, 2, 2, 2);
            content.Children.Add(retry);

            conversion = new StackPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
            var currencies = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 6) };
            vnd = Ui.Button("동 → 원", delegate { ChooseCurrency(false); });
            krw = Ui.Button("원 → 동", delegate { ChooseCurrency(true); });
            foreach (var choice in new[] { vnd, krw })
            {
                choice.Height = 28;
                choice.Padding = new Thickness(0);
                choice.FontSize = 12;
                choice.HorizontalContentAlignment = HorizontalAlignment.Center;
            }
            vnd.Margin = new Thickness(0, 0, 2, 0);
            krw.Margin = new Thickness(2, 0, 0, 0);
            AutomationProperties.SetName(vnd, "베트남 동을 원화로 환산");
            AutomationProperties.SetName(krw, "원화를 베트남 동으로 환산");
            currencies.Children.Add(vnd);
            currencies.Children.Add(krw);
            conversion.Children.Add(currencies);
            converted = Ui.Text("", 14, Ui.Accent, true);
            converted.TextWrapping = TextWrapping.Wrap;
            converted.MinHeight = 23;
            converted.Margin = new Thickness(0, 5, 0, 0);
            input = new InlineEntry("환산할 금액", "금액 입력", feed.Amount, 29, feed.SetAmount,
                help: "선택한 통화의 숫자만 입력하면 바로 환산합니다.", keepText: true, onInput: feed.SetAmount);
            SetCurrency(preferences != null && preferences.Size.CurrencyFromWon);
            if (preferences != null) preferences.Changed += OnPreferencesChanged;
            conversion.Children.Add(input);
            conversion.Children.Add(converted);
            content.Children.Add(conversion);
            SetOpen(preferences == null || preferences.Size.ShowConversion);
            feed.AmountChanged += OnAmountChanged;
            feed.Changed += Update;
            Update(null, EventArgs.Empty);
            Tick(DateTime.UtcNow);
        }

        private void SetCurrency(bool won)
        {
            fromWon = won;
            vnd.Background = won ? Ui.Raised : Ui.Accent;
            vnd.Foreground = won ? Ui.Dim : Ui.AccentInk;
            krw.Background = won ? Ui.Accent : Ui.Raised;
            krw.Foreground = won ? Ui.AccentInk : Ui.Dim;
            AutomationProperties.SetItemStatus(vnd, won ? "" : "선택됨");
            AutomationProperties.SetItemStatus(krw, won ? "선택됨" : "");
            input.SetPrompt("환산할 금액", won ? "원화 금액" : "베트남 동 금액", "숫자만 입력하면 바로 환산합니다.");
            ShowAmount(feed.Amount);
        }

        private void ChooseCurrency(bool won)
        {
            SetCurrency(won);
            if (preferences != null && preferences.Size.CurrencyFromWon != won)
            {
                var next = preferences.Size.Copy();
                next.CurrencyFromWon = won;
                preferences.Apply(next);
                if (!preferences.Save()) converted.ToolTip = "다음 실행에 적용할 통화를 저장하지 못했어요.";
            }
            input.Begin();
        }

        private void OnPreferencesChanged(object sender, EventArgs args)
        {
            if (fromWon != preferences.Size.CurrencyFromWon) SetCurrency(preferences.Size.CurrencyFromWon);
            SetOpen(preferences.Size.ShowConversion);
        }

        private void OnAmountChanged(object sender, EventArgs args)
        {
            input.SetText(feed.Amount);
            ShowAmount(feed.Amount);
        }

        private void ShowAmount(string value)
        {
            converted.Foreground = Ui.Accent;
            if (String.IsNullOrWhiteSpace(value)) { converted.Text = ""; return; }
            if (feed.Quote == null) { converted.Text = "시세를 기다리는 중"; return; }
            try { converted.Text = feed.Quote.ConvertAmount(value, fromWon); }
            catch (PlannerInputException e) { converted.Foreground = Ui.Warning; converted.Text = e.Message; }
        }

        private void ToggleConversion()
        {
            var opening = conversion.Visibility != Visibility.Visible;
            SetOpen(opening);
            if (preferences != null)
            {
                var next = preferences.Size.Copy();
                next.ShowConversion = opening;
                preferences.Apply(next);
                preferences.Save();
            }
            if (opening) input.Begin();
        }

        private void SetOpen(bool opening)
        {
            if (!opening) input.CloseKeyboard(true);
            conversion.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
            toggle.Content = opening ? "접기" : "환산";
        }

        private void Update(object sender, EventArgs args)
        {
            var quote = feed.Quote;
            retry.Visibility = feed.Failed ? Visibility.Visible : Visibility.Collapsed;
            retry.IsEnabled = feed.CanRetry;
            retry.Content = feed.CanRetry ? "다시 조회" : "재시도 대기 중";
            if (quote == null)
            {
                price.Text = feed.Failed ? "환율을 받지 못했어요" : "환율 조회 중…";
                date.Text = feed.Failed ? "자동 재시도 예정" : "";
                inverse.Text = "";
                return;
            }
            var zone = TimeSpan.FromHours(7);
            var asOf = DateTimeOffset.FromUnixTimeSeconds(quote.AsOfUnix).ToOffset(zone);
            var cached = feed.Failed || feed.CheckedUnix == 0 || !quote.IsWise;
            var old = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - quote.AsOfUnix > 15 * 60;
            var state = cached ? "저장 시세" : old ? "최근 고시" : "실시간";
            const decimal referenceDong = 500000m;
            var won = Decimal.Round(referenceDong / quote.DongPerWon, 0, MidpointRounding.AwayFromZero);
            price.Text = referenceDong.ToString("N0", CultureInfo.InvariantCulture) + " VND = ₩" + won.ToString("N0", CultureInfo.InvariantCulture);
            inverse.Text = "1원 = " + quote.DongPerWon.ToString("#,0.0", CultureInfo.InvariantCulture) + "동  ·  1만원 = " +
                (quote.DongPerWon * 10000m).ToString("#,0", CultureInfo.InvariantCulture) + "동";
            date.Text = state + " · " + asOf.ToString("MM.dd HH:mm", CultureInfo.InvariantCulture) + " 베트남 시각";
            source.Content = quote.IsWise ? "Wise ↗" : "ExchangeRate-API ↗";
            source.ToolTip = quote.IsWise ? "Wise 시장 중간환율" : "Rates By Exchange Rate API";
            ToolTip = asOf.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture) + " 시세 · 매분 조회 · 1원 ≈ " +
                quote.DongPerWon.ToString("0.####", CultureInfo.InvariantCulture) + "동";
            if (feed.CheckedUnix != 0) ToolTip += "\n최근 확인 " +
                DateTimeOffset.FromUnixTimeSeconds(feed.CheckedUnix).ToOffset(zone).ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " (베트남)";
            ShowAmount(feed.Amount);
        }

        internal void Tick(DateTime utc)
        {
            var next = utc.Ticks / TimeSpan.TicksPerMinute;
            if (next == minute) return;
            minute = next;
            var kr = utc.AddHours(9);
            var vn = utc.AddHours(7);
            korea.Text = kr.ToString("HH:mm", CultureInfo.InvariantCulture);
            vietnam.Text = vn.ToString("HH:mm", CultureInfo.InvariantCulture);
            koreaNote.Text = kr.ToString("M/d", CultureInfo.InvariantCulture) + " " + AssistantContext.Weekday(kr) +
                (FieldPlan.IsWorkday(kr, 1) ? "" : " · 휴무일");
            vietnam.ToolTip = vn.ToString("M/d", CultureInfo.InvariantCulture) + " " + AssistantContext.Weekday(vn) + (FieldPlan.IsWorkday(vn, 2) ? "" : " · 휴무일");
        }

        public void Dispose()
        {
            feed.Changed -= Update;
            feed.AmountChanged -= OnAmountChanged;
            if (preferences != null) preferences.Changed -= OnPreferencesChanged;
        }
    }
}
