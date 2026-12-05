using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class CableSizePanel : StackPanel
    {
        private enum CableProfile { Hookup, Multicore, Metric, Panel }
        private readonly ComboBox profile, mode, route, temperature, terminal, cores, coreTemperature;
        private readonly TextBox amps, power, volts, pf, correction, coreAmps;
        private readonly FrameworkElement ampField, powerField, pfField, loadRow, electricalRow, metricRow, panelRow, coreLoadRow, coreRow;
        private readonly TextBlock size, details, conditions, resultHeading;
        private readonly Button reference;
        private CableProfile Profile { get { return (CableProfile)profile.SelectedIndex; } }

        internal CableSizePanel()
        {
            profile = CalculatorUi.Choice("선정 기준", 0, "UL 1015 단심선 · ONAMBA",
                "멀티케이블 · 센서/PLC 신호선 (KURAMO KVC-36)",
                "장비 동력선 · 단심/다심 (IEC 60204-1)", "제어반 내부 동력선 (UL 508A)");
            Children.Add(CalculatorUi.Row(CalculatorUi.Field("케이블 종류 · 선정 기준", profile)));

            mode = CalculatorUi.Choice("부하 입력 방식", 0, "부하 전류 (A)", "직류 입력 (kW)", "단상 입력 (kW)", "3상 입력 (kW)");
            amps = CalculatorUi.Input("부하 전류 A", "");
            power = CalculatorUi.Input("입력 유효전력 kW", "");
            ampField = CalculatorUi.Field("부하 전류 (A)", amps);
            powerField = CalculatorUi.Field("입력 유효전력 (kW)", power);
            var amount = new Grid();
            amount.Children.Add(ampField);
            amount.Children.Add(powerField);
            loadRow = CalculatorUi.Row(CalculatorUi.Field("부하 입력 방식", mode), amount);
            Children.Add(loadRow);
            cores = CalculatorUi.Choice("케이블 전체 심수", Array.IndexOf(CableSizing.MulticoreCounts, 4),
                CableSizing.MulticoreCounts.Select(n => n + "심").ToArray());
            coreAmps = CalculatorUi.Input("심선 한 가닥당 전류 A", "");
            coreLoadRow = CalculatorUi.Row(CalculatorUi.Field("심선 한 가닥당 최대 부하 전류 (A)", coreAmps));
            Children.Add(coreLoadRow);
            var temperatures = new[] { "30 °C", "35 °C", "40 °C", "45 °C", "50 °C", "55 °C", "60 °C" };
            coreTemperature = CalculatorUi.Choice("멀티케이블 주위 온도", 0, temperatures);
            coreRow = CalculatorUi.Row(CalculatorUi.Field("케이블 전체 심수", cores), CalculatorUi.Field("주위 온도", coreTemperature));
            Children.Add(coreRow);

            volts = CalculatorUi.Input("전압 V", "");
            pf = CalculatorUi.Input("역률", "0.85");
            pfField = CalculatorUi.Field("역률 (0 초과 ~ 1)", DesignUi.Locked(pf));
            electricalRow = CalculatorUi.Row(CalculatorUi.Field("전압 (V · 3상은 선간)", volts), pfField);
            Children.Add(electricalRow);

            route = CalculatorUi.Choice("포설 방식", 1, "B1 · 단심 전선관/덕트", "B2 · 다심 전선관/덕트", "C · 벽면 직접 고정", "E · 개방형 트레이");
            temperature = CalculatorUi.Choice("주위 온도", 2, temperatures);
            metricRow = CalculatorUi.Row(CalculatorUi.Field("포설 방식", route), CalculatorUi.Field("주위 온도", temperature));
            Children.Add(metricRow);
            terminal = CalculatorUi.Choice("단자·전선 최저 정격", 0, "60 °C 열", "75 °C 열");
            panelRow = CalculatorUi.Row(CalculatorUi.Field("단자·전선 중 낮은 온도 정격", terminal));
            Children.Add(panelRow);
            correction = CalculatorUi.Input("추가 보정계수", "1");
            correction.ToolTip = "단독 기준은 1입니다. 집합 포설 등 추가 감쇄가 있으면 해당 조건의 계수를 입력하세요.";
            Children.Add(CalculatorUi.Row(CalculatorUi.Field("추가 보정계수 (단독 기준 1)", DesignUi.Locked(correction))));
            var outcome = new StackPanel();
            resultHeading = Ui.Text("", 12, Ui.Dim);
            outcome.Children.Add(resultHeading);
            size = Ui.Text("—", 24, DesignUi.Paper, true);
            size.TextWrapping = TextWrapping.Wrap;
            size.Margin = new Thickness(0, 3, 0, 1);
            outcome.Children.Add(size);
            details = CalculatorUi.Paragraph("", 12, Ui.Ink);
            outcome.Children.Add(details);
            // Result first, like the other calculator tabs, so changing an input shows its effect without scrolling.
            var heading = DesignUi.Title("케이블 선정");
            heading.FontSize = 20;
            heading.Margin = new Thickness(0, 0, 0, 8);
            Children.Insert(0, heading);
            Children.Insert(1, new Border { Child = outcome, Background = DesignUi.BluePanel, CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 12) });
            conditions = CalculatorUi.Paragraph("", 11, Ui.Dim);
            conditions.Margin = new Thickness(1, 8, 1, 2);
            Children.Add(conditions);
            reference = Ui.Button("", delegate
            {
                try { DesktopLink.Open(new Uri((string)reference.Tag)); }
                catch (PlannerInputException e) { details.Text = e.Message; }
            }, null, Ui.Accent);
            reference.HorizontalAlignment = HorizontalAlignment.Left;
            reference.Padding = new Thickness(0, 2, 5, 3);
            reference.FontSize = 11;
            Children.Add(reference);
            profile.SelectionChanged += delegate { SetProfile(); Update(); };
            foreach (var picker in new[] { mode, route, temperature, terminal, cores, coreTemperature }) picker.SelectionChanged += delegate { Update(); };
            foreach (var box in new[] { amps, power, volts, pf, correction, coreAmps }) box.TextChanged += delegate { Update(); };
            SetProfile();
            Update();
        }

        private void SetProfile()
        {
            var multi = Profile == CableProfile.Multicore;
            coreLoadRow.Visibility = coreRow.Visibility = multi ? Visibility.Visible : Visibility.Collapsed;
            loadRow.Visibility = multi ? Visibility.Collapsed : Visibility.Visible;
            metricRow.Visibility = Profile == CableProfile.Metric ? Visibility.Visible : Visibility.Collapsed;
            panelRow.Visibility = Profile == CableProfile.Panel ? Visibility.Visible : Visibility.Collapsed;
            resultHeading.Text = Profile == CableProfile.Hookup || multi ? "제조사 제품표 기준 후보" : "허용전류 기준 후보";
            switch (Profile)
            {
                case CableProfile.Hookup:
                    conditions.Text = "ONAMBA UL 1015 · 기기 내부 고정 배선 · 주위 30 °C 제품표. 묶음·덕트 배선에는 실제 포설 보정과 단자 정격을 적용하세요.";
                    reference.Content = "ONAMBA · UL 1015 규격·전류표 ↗";
                    reference.Tag = "https://www.onamba.co.jp/products/wire-cable-products/772/";
                    break;
                case CableProfile.Multicore:
                    conditions.Text = "KURAMO KVC-36 비차폐 신호선 · 공기 중 케이블 1본. 전체 심수별 제품표와 주위 온도 보정을 적용합니다. 단면적은 한 가닥 기준입니다.";
                    reference.Content = "KURAMO · KVC-36 심수별 전류표 ↗";
                    reference.Tag = "https://www.kuramo.co.jp/catalog_e/fa/kvc_36.pdf#page=2";
                    break;
                case CableProfile.Metric:
                    conditions.Text = "동도체·PVC 70 °C 동력선, 부하도체 3개 기준. AWG 범위는 단면적 비교용입니다. 보호기기 정격과 전압강하를 확인하세요.";
                    reference.Content = "IEC 60204-1 · 표 6 및 부속서 D ↗";
                    reference.Tag = "https://webstore.iec.ch/en/publication/71256";
                    break;
                case CableProfile.Panel:
                    conditions.Text = "제어반 내부 동도체 · 주위 40 °C 이하 · 단일 연속 동력부하의 125%. 단자·전선 중 낮은 정격과 보호기기 정격을 적용하세요.";
                    reference.Content = "Schneider Electric · UL 508A 표 28.1 ↗";
                    reference.Tag = "https://download.se.com/files?p_Doc_Ref=CPTG005_EN#page=37";
                    break;
            }
        }

        private static decimal Read(TextBox box, string label)
        {
            decimal number;
            if (!Decimal.TryParse(box.Text.Trim().Normalize(NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out number)) throw new PlannerInputException(label + " 값을 숫자로 입력하세요.");
            return number;
        }

        private void Update()
        {
            var kind = (LoadInput)mode.SelectedIndex;
            var multi = Profile == CableProfile.Multicore;
            var watts = !multi && kind != LoadInput.Amps;
            var ac = watts && kind != LoadInput.DcPower;
            ampField.Visibility = watts ? Visibility.Collapsed : Visibility.Visible;
            powerField.Visibility = electricalRow.Visibility = watts ? Visibility.Visible : Visibility.Collapsed;
            pfField.Visibility = ac ? Visibility.Visible : Visibility.Collapsed;
            size.Text = "—";
            details.Foreground = Ui.Dim;
            var input = multi ? coreAmps : watts ? power : amps;
            if (String.IsNullOrWhiteSpace(input.Text))
            {
                details.Text = multi ? "가장 큰 전류가 흐르는 심선 한 가닥의 전류를 입력하세요." :
                    watts ? "부하의 전기 입력전력을 입력하세요." : "부하 전류를 입력하세요.";
                return;
            }
            try
            {
                var voltage = watts ? Read(volts, "전압") : 0;
                if (Profile == CableProfile.Hookup && voltage > (ac ? 600 : 750))
                    throw new PlannerInputException("ONAMBA UL 1015의 전압 정격(AC 600 V, DC 750 V)을 초과합니다.");
                var load = CableSizing.LoadAmps(multi ? LoadInput.Amps : kind, Read(input, watts ? "입력전력" : "전류"),
                    voltage, ac ? Read(pf, "역률") : 1);
                var factor = Read(correction, "보정계수");
                CableCandidate answer;
                switch (Profile)
                {
                    case CableProfile.Hookup: answer = CableSizing.HookupSize(load, factor);
                    break;
                    case CableProfile.Multicore:
                        answer = CableSizing.MulticoreSize(load, CableSizing.MulticoreCounts[cores.SelectedIndex], 30 + coreTemperature.SelectedIndex * 5, factor);
                        break;
                    case CableProfile.Metric:
                        answer = CableSizing.MetricSize(load, (CableRoute)route.SelectedIndex, 30 + temperature.SelectedIndex * 5, factor);
                        break;
                    default: answer = CableSizing.PanelSize(load, terminal.SelectedIndex == 0 ? 60 : 75, factor);
                    break;
                }
                size.Text = answer.Size + "  ·  " + answer.AlternateSize;
                details.Foreground = Ui.Ink;
                details.Text = (multi ? "심선당 부하 " : "부하 ") + Amps(load) + (Profile == CableProfile.Panel ? " × 1.25 = " + Amps(answer.Required) : "") +
                    "\n보정 후 허용전류 " + Amps(answer.Permitted) + "  (표 " + Amps(answer.BaseRating) + ")";
            }
            catch (PlannerInputException e) { details.Text = e.Message; details.Foreground = Ui.Warning; }
            catch (OverflowException) { details.Text = "계산 가능한 부하 범위를 초과합니다."; details.Foreground = Ui.Warning; }
            catch (DivideByZeroException) { details.Text = "전압과 역률을 확인하세요."; details.Foreground = Ui.Warning; }
        }

        private static string Amps(decimal value) { return value.ToString("0.##", CultureInfo.InvariantCulture) + " A"; }
    }
}
