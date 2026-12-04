using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CtrlDesk
{
    // One page for a capacity review: paste the load list, read the whole chain (load → breaker → cable → drop),
    // then type the local team's figures to see only what differs.
    internal sealed class CapacityReviewPanel : StackPanel
    {
        internal static readonly Brush Alert = DesignUi.Paint(255, 120, 120);
        private static readonly Brush AlertPanel = DesignUi.Paint(72, 34, 40);
        private readonly TextBox paste = new TextBox(), diversity = DesignUi.Box("부등률", "1"), safety = DesignUi.Box("설계 안전율", "1.25"),
            fault = DesignUi.Box("예상 단락전류 kA", ""), length = DesignUi.Box("케이블 편도 길이 m", "30"), limit = DesignUi.Box("허용 전압강하 %", "3"),
            theirKw = DesignUi.Box("현지 총 용량 kW", ""), theirAmps = DesignUi.Box("현지 설계전류 A", ""), theirTrip = DesignUi.Box("현지 메인 차단기 AT", ""),
            theirCable = DesignUi.Box("현지 케이블 SQ", ""), theirDrop = DesignUi.Box("현지 전압강하 %", ""), basePf = DesignUi.Box("기본 역률", "0.9");
        private readonly ChoiceStrip supply = new ChoiceStrip(0, "380 V 3상", "220 V 3상", "220 V 단상");
        private readonly TextBox lineVolts = DesignUi.Box("계통 전압 직접 입력", "");
        private readonly ComboBox kwBasis = CalculatorUi.Choice("현지 전력 기준",0,"문서 기준 미확인","설비 합계 · 원문","설비 합계 · 동일 구성으로 피크 환산","피크 수요");
        private readonly ComboBox route = CalculatorUi.Choice("용량 검토 포설 방식", 1, "B1 · 단심 덕트", "B2 · 다심 덕트", "C · 벽면 고정", "E · 개방 트레이"),
            ambient = CalculatorUi.Choice("용량 검토 주위 온도", 2, "30 °C", "35 °C", "40 °C", "45 °C", "50 °C", "55 °C", "60 °C");
        private readonly TextBlock parsed = DesignUi.Hint(""), problem = DesignUi.Hint(""), loadValue = DesignUi.Title("—"), loadDetail = DesignUi.Hint(""),
            ampsValue = DesignUi.Title("—"), ampsDetail = DesignUi.Hint(""), breakerValue = DesignUi.Title("—"), breakerDetail = DesignUi.Hint(""),
            cableValue = DesignUi.Title("—"), cableDetail = DesignUi.Hint(""), verdict = Ui.Text("", 13, DesignUi.Paper, true);
        private readonly Grid loadTable = new Grid();
        private readonly StackPanel findings = new StackPanel();
        private CapacityConditions conditions;
        private PastedLoads loads;
        internal CapacityResult Result { get; private set; }
        internal ReviewFinding[] Findings { get; private set; }

        internal CapacityReviewPanel()
        {
            var head = new DockPanel();
            var copy = DesignUi.Action("검토 결과 복사", delegate { Copy(); });
            DockPanel.SetDock(copy, Dock.Right);
            head.Children.Add(copy);
            var title = DesignUi.Title("용량 검토");
            title.FontSize = 20;
            title.VerticalAlignment = VerticalAlignment.Center;
            head.Children.Add(title);
            Children.Add(head);
            var intro = DesignUi.Hint("부하 목록 → 최대 수요 → 메인 차단기 → 케이블 · 전압강하. 현지 팀 값을 3번에 넣으면 다른 항목만 표시합니다.");
            intro.Margin = new Thickness(0, 2, 0, 10);
            Children.Add(intro);

            var tiles = new Grid();
            var tileSet = new[] { Tile("최대 수요", loadValue, loadDetail), Tile("설계전류", ampsValue, ampsDetail),
                Tile("메인 차단기", breakerValue, breakerDetail), Tile("케이블 · 전압강하", cableValue, cableDetail) };
            for (var i = 0; i < tileSet.Length; i++)
            {
                tiles.ColumnDefinitions.Add(new ColumnDefinition());
                tileSet[i].Margin = new Thickness(i == 0 ? 0 : 4, 0, i == tileSet.Length - 1 ? 0 : 4, 0);
                Grid.SetColumn(tileSet[i], i);
                tiles.Children.Add(tileSet[i]);
            }
            breakerValue.Foreground = DesignUi.Blue;
            AutomationProperties.SetName(breakerValue, "용량 검토 메인 차단기");
            AutomationProperties.SetName(cableValue, "용량 검토 케이블");
            Children.Add(tiles);
            problem.Foreground = Alert;
            problem.Margin = new Thickness(2, 6, 0, 0);
            problem.Visibility = Visibility.Collapsed;
            Children.Add(problem);

            var list = new StackPanel();
            var listActions = new StackPanel { Orientation = Orientation.Horizontal };
            listActions.Children.Add(DesignUi.Action("붙여넣기 (Ctrl+V)", delegate { PasteClipboard(); }));
            listActions.Children.Add(Spaced(DesignUi.Action("예시", delegate { paste.Text = CapacityReview.Example; })));
            listActions.Children.Add(Spaced(DesignUi.Action("지우기", delegate { paste.Text = ""; })));
            list.Children.Add(DesignUi.Heading("1. 부하 목록", listActions));
            var how = DesignUi.Hint("엑셀에서 부하명 · 정격 kW(또는 kVA) · 수량 · 역률 · 효율 % · 수용률 % 칸을 복사한 뒤 이 화면에서 Ctrl+V. " +
                "제목 줄이 있으면 열 이름으로 찾고, 효율이 있으면 출력 kW로 봅니다.");
            how.Margin = new Thickness(0, 4, 0, 0);
            list.Children.Add(how);
            parsed.Margin = new Thickness(0, 6, 0, 0);
            parsed.Foreground = DesignUi.Mint;
            list.Children.Add(parsed);
            list.Children.Add(new Border { Child = loadTable, Background = DesignUi.Inset, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6), Margin = new Thickness(0, 6, 0, 0) });
            paste.AcceptsReturn = true;
            paste.AcceptsTab = true;
            paste.TextWrapping = TextWrapping.NoWrap;
            paste.FontFamily = new FontFamily("Consolas, Malgun Gothic");
            paste.FontSize = 12.5;
            paste.MinHeight = 90;
            paste.MaxHeight = 200;
            paste.Margin = new Thickness(0, 6, 0, 0);
            paste.Background = DesignUi.Inset;
            paste.Foreground = DesignUi.Paper;
            paste.BorderBrush = DesignUi.Edge;
            paste.CaretBrush = DesignUi.Paper;
            paste.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            paste.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            paste.Padding = new Thickness(6, 4, 6, 4);
            AutomationProperties.SetName(paste, "부하 목록 붙여넣기");
            list.Children.Add(new Expander { Header = "원본 텍스트 직접 고치기 (탭 구분)", Foreground = DesignUi.Muted, Content = paste,
                Margin = new Thickness(0, 8, 0, 0) });
            Children.Add(Section(list));

            var setup = new StackPanel();
            setup.Children.Add(DesignUi.Heading("2. 계통 · 조건", supply));
            setup.Children.Add(CalculatorUi.Field("도면 전압 V · 비우면 선택 계통 적용",lineVolts));
            var locks = DesignUi.Hint("자물쇠가 걸린 칸은 설계 기준값이에요. 자물쇠를 눌러야 고칠 수 있어요.");
            locks.Margin = new Thickness(0, 4, 0, 0);
            setup.Children.Add(locks);
            setup.Children.Add(Line(CalculatorUi.Field("설계 안전율", DesignUi.Locked(safety)), CalculatorUi.Field("부등률 (1 이상)", DesignUi.Locked(diversity)),
                CalculatorUi.Field("기본 역률 (목록에 없을 때)", DesignUi.Locked(basePf)), CalculatorUi.Field("허용 전압강하 (%)", DesignUi.Locked(limit))));
            setup.Children.Add(Line(CalculatorUi.Field("케이블 편도 길이 (m)", length), CalculatorUi.Field("포설 방식", route),
                CalculatorUi.Field("주위 온도", ambient), CalculatorUi.Field("예상 단락전류 (kA, 선택)", fault)));
            Children.Add(Section(setup));

            var review = new StackPanel();
            review.Children.Add(DesignUi.Heading("3. 현지 팀 값 비교", null));
            review.Children.Add(CalculatorUi.Field("현지 문서의 전력 기준",kwBasis));
            var reviewHint = DesignUi.Hint("현지 문서에 있는 값만 넣으세요. 빈칸은 비교하지 않습니다.");
            reviewHint.Margin = new Thickness(0, 4, 0, 0);
            review.Children.Add(reviewHint);
            review.Children.Add(Line(CalculatorUi.Field("총 용량 (kW)", theirKw), CalculatorUi.Field("설계전류 (A)", theirAmps),
                CalculatorUi.Field("메인 차단기 (AT)", theirTrip), CalculatorUi.Field("케이블 (SQ)", theirCable), CalculatorUi.Field("전압강하 (%)", theirDrop)));
            verdict.Margin = new Thickness(0, 12, 0, 6);
            verdict.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetName(verdict, "용량 검토 판정");
            review.Children.Add(verdict);
            review.Children.Add(findings);
            Children.Add(Section(review));

            paste.TextChanged += delegate { Update(); };
            foreach (var box in new[] { diversity, safety, fault, length, limit, basePf, theirKw, theirAmps, theirTrip, theirCable, theirDrop })
                box.TextChanged += delegate { Update(); };
            lineVolts.TextChanged += delegate { Update(); };
            kwBasis.SelectionChanged += delegate { Update(); };
            supply.Changed += delegate { lineVolts.Clear(); Update(); };
            route.SelectionChanged += delegate { Update(); };
            ambient.SelectionChanged += delegate { Update(); };
            // Ctrl+V anywhere on this tab (outside a text box) replaces the load list with what Excel copied.
            Window host = null;
            Loaded += delegate
            {
                if (host != null) return;
                host = Window.GetWindow(this);
                if (host == null) return;
                host.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (IsVisible && e.Key == Key.V && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && !(Keyboard.FocusedElement is TextBox))
                    { e.Handled = true; PasteClipboard(); }
                };
            };
            paste.Text = CapacityReview.Example;
        }

        private static FrameworkElement Spaced(FrameworkElement e) { e.Margin = new Thickness(6, 0, 0, 0); return e; }

        private void PasteClipboard()
        {
            try
            {
                var text = Clipboard.ContainsText() ? Clipboard.GetText() : "";
                if (String.IsNullOrWhiteSpace(text)) { Say("클립보드에 텍스트가 없어요. 엑셀에서 부하 목록을 먼저 복사하세요.", Alert); return; }
                paste.Text = text.TrimEnd('\r', '\n');
            }
            catch (System.Runtime.InteropServices.ExternalException) { Say("클립보드를 읽을 수 없어요. 다시 시도하세요.", Alert); }
        }

        private void Say(string text, Brush ink)
        {
            problem.Text = text;
            problem.Foreground = ink;
            problem.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private static Border Section(UIElement child)
        {
            var card = DesignUi.Card(child);
            card.Margin = new Thickness(0, 10, 0, 0);
            return card;
        }

        private static Grid Line(params UIElement[] fields)
        {
            var row = CalculatorUi.Row(fields);
            row.Margin = new Thickness(0, 10, 0, 0);
            return row;
        }

        private static Border Tile(string caption, TextBlock value, TextBlock detail)
        {
            var s = new StackPanel();
            s.Children.Add(Ui.Text(caption, 12, DesignUi.Muted, true));
            value.FontSize = 19;
            value.TextWrapping = TextWrapping.Wrap;
            value.Margin = new Thickness(0, 2, 0, 2);
            s.Children.Add(value);
            s.Children.Add(detail);
            return DesignUi.Card(s, 11);
        }

        private static decimal? Optional(TextBox box)
        {
            if (String.IsNullOrWhiteSpace(box.Text)) return null;
            var value = CapacityReview.Area(box.Text);
            if (!value.HasValue) throw new PlannerInputException(AutomationProperties.GetName(box) + " 값을 숫자로 입력하세요.");
            return value;
        }

        private void Update()
        {
            Say("", Alert);
            Result = null;
            Findings = new ReviewFinding[0];
            decimal fallback;
            var pfOk = Decimal.TryParse(basePf.Text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out fallback) && fallback > 0 && fallback <= 1;
            loads = CapacityReview.Parse(paste.Text, pfOk ? fallback : .9m);
            ShowLoads();
            if (!pfOk) { Clear(); Say("기본 역률은 0 초과 1 이하로 입력하세요.", Alert); return; }
            try
            {
                conditions = new CapacityConditions { Supply = supply.Selected, Diversity = DesignUi.Read(diversity), Safety = DesignUi.Read(safety),
                    Length = DesignUi.Read(length), DropLimit = DesignUi.Read(limit), FaultKa = Optional(fault),
                    LineVolts = String.IsNullOrWhiteSpace(lineVolts.Text) ? (decimal?)null : DesignUi.Read(lineVolts),
                    Route = (CableRoute)route.SelectedIndex, Ambient = 30 + 5 * ambient.SelectedIndex };
                if (loads.Rows.Length == 0) { Clear(); return; }
                Result = CapacityReview.Evaluate(loads.Rows, conditions);
                var theirs = new LocalFigures { Kw = Optional(theirKw), Amps = Optional(theirAmps), Trip = Optional(theirTrip),
                    CableSq = Optional(theirCable), DropPercent = Optional(theirDrop), KwBasis = kwBasis.SelectedIndex==3?"peak":kwBasis.SelectedIndex==2?"convert":"raw" };
                Findings = CapacityReview.Compare(Result, theirs, conditions);
                ShowResult();
                ShowFindings(theirs.Any);
            }
            catch (PlannerInputException e) { Clear(); Say(e.Message, Alert); }
        }

        private void Clear()
        {
            foreach (var t in new[] { loadValue, ampsValue, breakerValue, cableValue }) t.Text = "—";
            foreach (var t in new[] { loadDetail, ampsDetail, breakerDetail, cableDetail }) t.Text = "";
            verdict.Text = "";
            findings.Children.Clear();
        }

        private void ShowLoads()
        {
            parsed.Foreground = loads.Rows.Length > 0 ? DesignUi.Mint : DesignUi.Muted;
            parsed.Text = (loads.Rows.Length > 0 ? "✓ " + loads.Rows.Length + "건 인식" : "인식된 부하 없음") +
                (loads.Notes.Length > 0 ? " · " + String.Join(" ", loads.Notes) : "");
            loadTable.Children.Clear();
            loadTable.RowDefinitions.Clear();
            loadTable.ColumnDefinitions.Clear();
            foreach (var width in new[] { 2.4, 1.0, .9, .6, .7, .7, .7, 1.0, 1.0 })
                loadTable.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
            AddRow(new[] { "부하", "기준", "정격", "수량", "역률", "효율", "수용률", "입력 kW", "수요 kW" }, 0, Kind.Header);
            decimal totalKw = 0, totalDemand = 0, count = 0;
            var shown = Math.Min(loads.Rows.Length, 40);
            for (var i = 0; i < loads.Rows.Length; i++)
            {
                var r = loads.Rows[i];
                var kw = r.Rating * r.Quantity;
                if (r.Basis == PowerBasis.OutputKw && r.Efficiency > 0) kw = kw * 100 / r.Efficiency;
                if (r.Basis == PowerBasis.InputKva) kw *= r.PowerFactor;
                var demand = kw * r.Demand / 100;
                totalKw += kw;
                totalDemand += demand;
                count += r.Quantity;
                if (i >= shown) continue;
                AddRow(new[] { r.Name, r.Basis == PowerBasis.OutputKw ? "출력 kW" : r.Basis == PowerBasis.InputKva ? "입력 kVA" : "입력 kW",
                    DesignUi.F(r.Rating, "0.###"), DesignUi.F(r.Quantity), DesignUi.F(r.PowerFactor, "0.00"),
                    r.Basis == PowerBasis.OutputKw ? DesignUi.F(r.Efficiency) + "%" : "—", DesignUi.F(r.Demand) + "%",
                    DesignUi.F(kw, "0.##"), DesignUi.F(demand, "0.##") }, i + 1, i % 2 == 1 ? Kind.Shaded : Kind.Plain);
            }
            var next = shown + 1;
            if (loads.Rows.Length > shown) AddRow(new[] { "… 외 " + (loads.Rows.Length - shown) + "건", "", "", "", "", "", "", "", "" }, next++, Kind.Plain);
            if (loads.Rows.Length > 0)
                AddRow(new[] { "합계", "", "", DesignUi.F(count), "", "", "", DesignUi.F(totalKw, "0.#"), DesignUi.F(totalDemand, "0.#") }, next, Kind.Total);
        }

        private enum Kind { Header, Plain, Shaded, Total }
        private static readonly Brush Shade = DesignUi.Paint(30, 35, 43);

        private void AddRow(string[] cells, int row, Kind kind)
        {
            loadTable.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var header = kind == Kind.Header;
            var total = kind == Kind.Total;
            if (kind != Kind.Plain)
            {
                var band = new Border { Background = kind == Kind.Shaded ? Shade : Brushes.Transparent, BorderBrush = DesignUi.Edge,
                    BorderThickness = header ? new Thickness(0, 0, 0, 1) : total ? new Thickness(0, 1, 0, 0) : new Thickness(0),
                    Margin = new Thickness(-6, 0, -6, 0), CornerRadius = kind == Kind.Shaded ? new CornerRadius(4) : new CornerRadius(0) };
                Grid.SetRow(band, row);
                Grid.SetColumnSpan(band, cells.Length);
                loadTable.Children.Add(band);
            }
            for (var c = 0; c < cells.Length; c++)
            {
                var ink = header ? DesignUi.Muted : total || c >= 7 ? (c == 8 ? DesignUi.Blue : DesignUi.Paper) : c == 1 ? DesignUi.Muted : DesignUi.Paper;
                var t = Ui.Text(cells[c], 12.5, ink, header || total || c == 8);
                t.TextTrimming = TextTrimming.CharacterEllipsis;
                t.Margin = new Thickness(0, header ? 2 : 4, 8, header ? 5 : 4);
                if (c > 1) { t.TextAlignment = TextAlignment.Right; t.FontFamily = DesignUi.Digits; }
                if (c == 0) t.ToolTip = cells[c];
                Grid.SetRow(t, row);
                Grid.SetColumn(t, c);
                loadTable.Children.Add(t);
            }
        }

        private void ShowResult()
        {
            var l = Result.Load;
            loadValue.Text = DesignUi.F(l.PeakKw, "0.#") + " kW";
            loadDetail.Text = DesignUi.F(l.PeakKva, "0.#") + " kVA · 설비 " + DesignUi.F(l.TotalKva, "0.#") + " kVA · 역률 " + DesignUi.F(l.PowerFactor, "0.00");
            ampsValue.Text = DesignUi.F(l.DesignAmps, "0.#") + " A";
            ampsDetail.Text = "최대 " + DesignUi.F(l.PeakAmps, "0.#") + " A × 안전율 " + DesignUi.F(conditions.Safety) + " · " + DesignUi.F(l.Volts) + " V";
            breakerValue.Text = l.Trip > 0 ? l.Trip + " AT" : "선정 불가";
            breakerDetail.Text = l.Breaker != null ? l.Breaker.Model + " · Icu " + DesignUi.F(l.Breaker.Icu) + " kA" : Result.Notes.FirstOrDefault() ?? "";
            var choice = Result.Drop == null ? null : Result.Drop.Choice;
            cableValue.Text = choice == null ? "표 범위 초과" : choice.Wire.Size;
            cableDetail.Text = choice == null ? "" : choice.Wire.AlternateSize + " · 강하 " + DesignUi.F(choice.Percent, "0.##") + "% / " +
                DesignUi.F(conditions.DropLimit) + "% · 허용 " + DesignUi.F(choice.Wire.Permitted, "0.#") + " A";
            if (Result.Notes.Length > 0) Say(String.Join(" ", Result.Notes), Alert);
        }

        private void ShowFindings(bool any)
        {
            findings.Children.Clear();
            if (!any) { verdict.Foreground = DesignUi.Muted; verdict.Text = "현지 팀 값을 넣으면 여기에서 비교합니다."; return; }
            var flagged = Findings.Count(f => f.Differs);
            verdict.Foreground = flagged == 0 ? DesignUi.Mint : Alert;
            verdict.Text = "같은 기준으로 비교 " + Findings.Count(f=>!f.Incomparable) + " / 5   ·   수치 차이 " + flagged + "건";
            foreach (var f in Findings)
            {
                var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                foreach (var width in new[] { 1.0, 1.5, 1.4, 2.6 }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width, GridUnitType.Star) });
                var ink = f.Differs ? Alert : DesignUi.Mint;
                var cells = new[] { f.Item, "검토 " + f.Mine, "현지 " + f.Theirs, f.Note };
                for (var c = 0; c < cells.Length; c++)
                {
                    var t = Ui.Text(cells[c], 12, c == 3 ? ink : DesignUi.Paper, c == 0);
                    t.TextWrapping = TextWrapping.Wrap;
                    t.Margin = new Thickness(0, 0, 8, 0);
                    Grid.SetColumn(t, c);
                    row.Children.Add(t);
                }
                var frame = new Border { Child = row, Padding = new Thickness(8, 5, 8, 5), CornerRadius = new CornerRadius(6),
                    Background = f.Differs ? AlertPanel : DesignUi.Inset };
                AutomationProperties.SetName(frame, "검토 " + f.Item + (f.Differs ? " 다름" : " 일치"));
                findings.Children.Add(frame);
            }
        }

        internal string Summary() { return CapacityReview.Summary(loads, Result, conditions ?? new CapacityConditions(), Findings); }

        private void Copy()
        {
            try { Clipboard.SetText(Summary()); Say("검토 결과를 복사했어요. 메일이나 메신저에 붙여 넣으세요.", DesignUi.Mint); }
            catch (System.Runtime.InteropServices.ExternalException) { Say("클립보드를 쓸 수 없어요.", Alert); }
        }
    }
}
