using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace WorkCalendar
{
    internal sealed class BoltGrade
    {
        internal string Name, Note;
        internal decimal Tensile, Yield;
        internal bool Stainless;
        internal int MaxSize;
        internal decimal? LargeTensile, LargeYield;
    }

    internal sealed class BoltResult
    {
        internal decimal StressArea, Pitch, TensileN, YieldN, AllowN, ShearN, PreloadN, TorqueNm;
        internal List<string> Notes = new List<string>();
    }

    // Metric coarse-thread bolt strength from ISO 898-1 (carbon steel) and ISO 3506-1 (stainless) minimum values.
    internal static class BoltStrength
    {
        internal const decimal Gravity = 9.80665m;
        internal static readonly int[] Sizes = { 3, 4, 5, 6, 8, 10, 12, 14, 16, 18, 20, 22, 24, 27, 30, 33, 36, 42, 48 };
        private static readonly decimal[] Pitches = { .5m, .7m, .8m, 1m, 1.25m, 1.5m, 1.75m, 2m, 2m, 2.5m, 2.5m, 2.5m, 3m, 3m, 3.5m, 3.5m, 4m, 4.5m, 5m };
        // ISO 898-1 tensile stress area As = π/4·((d2 + d3)/2)², coarse pitch.
        private static readonly decimal[] Areas = { 5.03m, 8.78m, 14.2m, 20.1m, 36.6m, 58.0m, 84.3m, 115m, 157m, 192m, 245m, 303m, 353m, 459m, 561m, 694m, 817m, 1120m, 1470m };

        internal static readonly BoltGrade[] Grades =
        {
            new BoltGrade { Name = "SUS A2-50 · A4-50", Tensile = 500, Yield = 210, Stainless = true, MaxSize = 48,
                Note = "SUS304(A2)·SUS316(A4) 일반 등급. 큰 규격 SUS 볼트는 대부분 이 등급입니다." },
            new BoltGrade { Name = "SUS A2-70 · A4-70", Tensile = 700, Yield = 450, Stainless = true, MaxSize = 24,
                Note = "ISO 3506-1:2009 기준 M24까지 규정. 큰 규격은 제조사 성적서로 확인하세요." },
            new BoltGrade { Name = "SUS A2-80 · A4-80", Tensile = 800, Yield = 600, Stainless = true, MaxSize = 24,
                Note = "ISO 3506-1:2009 기준 M24까지 규정." },
            new BoltGrade { Name = "강 4.6", Tensile = 400, Yield = 240, MaxSize = 48, Note = "일반 연강 볼트" },
            new BoltGrade { Name = "강 4.8", Tensile = 420, Yield = 340, MaxSize = 48, Note = "일반 연강 볼트" },
            new BoltGrade { Name = "강 5.6", Tensile = 500, Yield = 300, MaxSize = 48, Note = "" },
            new BoltGrade { Name = "강 8.8 (고장력)", Tensile = 800, Yield = 640, LargeTensile = 830, LargeYield = 660, MaxSize = 48,
                Note = "M16 이하 800/640 MPa, M16 초과 830/660 MPa" },
            new BoltGrade { Name = "강 10.9 (고장력)", Tensile = 1040, Yield = 940, MaxSize = 48, Note = "" },
            new BoltGrade { Name = "강 12.9 (고장력)", Tensile = 1220, Yield = 1100, MaxSize = 48, Note = "" },
        };

        internal static int SizeIndex(int size)
        {
            var i = Array.IndexOf(Sizes, size);
            if (i < 0) throw new PlannerInputException("M" + size + "는 표에 없는 규격이에요.");
            return i;
        }

        internal static decimal Area(int size) { return Areas[SizeIndex(size)]; }

        // safety: allowable = yield / safety. friction: nut factor K for the tightening torque T = K·F·d.
        internal static BoltResult Evaluate(int size, BoltGrade grade, decimal safety, int count, decimal friction)
        {
            if (safety < 1) throw new PlannerInputException("안전율은 1 이상으로 입력하세요.");
            if (count < 1 || count > 500) throw new PlannerInputException("볼트 수는 1~500개로 입력하세요.");
            if (friction <= 0 || friction > .5m) throw new PlannerInputException("토크 계수 K는 0~0.5 사이로 입력하세요.");
            var i = SizeIndex(size);
            var large = size > 16;
            var rm = large && grade.LargeTensile.HasValue ? grade.LargeTensile.Value : grade.Tensile;
            var re = large && grade.LargeYield.HasValue ? grade.LargeYield.Value : grade.Yield;
            var result = new BoltResult { StressArea = Areas[i], Pitch = Pitches[i] };
            result.TensileN = Areas[i] * rm * count;
            result.YieldN = Areas[i] * re * count;
            result.AllowN = result.YieldN / safety;
            result.ShearN = result.AllowN * .6m;
            result.PreloadN = Areas[i] * re * .7m;
            result.TorqueNm = friction * result.PreloadN * size / 1000m;
            if (size > grade.MaxSize) result.Notes.Add(grade.Name + "은 표준상 M" + grade.MaxSize + "까지예요. M" + size + "는 제조사 성적서 값을 쓰세요.");
            if (!String.IsNullOrEmpty(grade.Note)) result.Notes.Add(grade.Note);
            if (grade.Stainless) result.Notes.Add("SUS 볼트는 체결 시 늘어붙음(갤링)이 생기기 쉬워 윤활제를 권장합니다.");
            return result;
        }

        internal static string Kgf(decimal newtons)
        {
            return (newtons / Gravity).ToString("#,0", CultureInfo.InvariantCulture) + " kgf";
        }

        internal static string Kn(decimal newtons)
        {
            return (newtons / 1000m).ToString("#,0.0", CultureInfo.InvariantCulture) + " kN";
        }
    }

    internal sealed class BoltPanel : StackPanel
    {
        private readonly ComboBox size, grade;
        private readonly TextBox safety, count, friction;
        private readonly TextBlock ultimate, yieldLoad, allow, shear, torque, detail, problem;

        internal BoltPanel()
        {
            Margin = new Thickness(0, 0, 8, 12);
            Children.Add(DesignUi.Title("볼트 강도"));
            Children.Add(DesignUi.Hint("규격과 재질을 고르면 볼트가 버티는 인장 하중을 kgf로 보여 줍니다. ISO 898-1(강)·ISO 3506-1(SUS) 최소값 기준입니다."));
            size = CalculatorUi.Choice("볼트 규격", Array.IndexOf(BoltStrength.Sizes, 30), BoltStrength.Sizes.Select(s => "M" + s).ToArray());
            grade = CalculatorUi.Choice("볼트 재질", 0, BoltStrength.Grades.Select(g => g.Name).ToArray());
            safety = DesignUi.Box("안전율", "3");
            count = DesignUi.Box("볼트 수", "1");
            friction = DesignUi.Box("토크 계수 K", "0.2");
            var inputs = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
            inputs.Children.Add(DesignUi.Columns(CalculatorUi.Field("규격 (보통나사)", size), CalculatorUi.Field("재질 · 강도 등급", grade), 12));
            var row = DesignUi.Columns(CalculatorUi.Field("안전율 (항복 기준)", safety), CalculatorUi.Field("볼트 수", count), 12);
            row.Margin = new Thickness(0, 8, 0, 0);
            inputs.Children.Add(row);
            Children.Add(DesignUi.Card(inputs));

            ultimate = Value("볼트 파단 하중");
            yieldLoad = Value("볼트 항복 하중");
            allow = Value("볼트 허용 인장 하중");
            shear = Value("볼트 허용 전단 하중");
            var tiles = new Grid { Margin = new Thickness(0, 10, 0, 0) };
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            tiles.ColumnDefinitions.Add(new ColumnDefinition());
            tiles.RowDefinitions.Add(new RowDefinition());
            tiles.RowDefinitions.Add(new RowDefinition { Height = new GridLength(10) });
            tiles.RowDefinitions.Add(new RowDefinition());
            Place(tiles, Tile("허용 인장 하중", allow, "항복 ÷ 안전율 · 실제 설계에 쓰는 값"), 0, 0);
            Place(tiles, Tile("항복 하중", yieldLoad, "이 이상이면 영구 변형"), 0, 2);
            Place(tiles, Tile("파단 하중", ultimate, "최소 인장강도 × 응력 단면적"), 2, 0);
            Place(tiles, Tile("허용 전단 하중 (참고)", shear, "허용 인장의 0.6배 · 나사부 전단"), 2, 2);
            Children.Add(tiles);

            var more = new StackPanel();
            torque = Ui.Text("", 15, DesignUi.Paper, true);
            more.Children.Add(Ui.Text("권장 체결 토크", 12, DesignUi.Muted));
            more.Children.Add(torque);
            var k = CalculatorUi.Field("토크 계수 K (건조 0.2 · 윤활 0.15)", friction);
            k.Margin = new Thickness(0, 8, 0, 0);
            more.Children.Add(k);
            detail = DesignUi.Hint("");
            detail.Margin = new Thickness(0, 8, 0, 0);
            more.Children.Add(detail);
            problem = Ui.Text("", 12, Ui.Warning);
            problem.TextWrapping = TextWrapping.Wrap;
            more.Children.Add(problem);
            var card = DesignUi.Card(more);
            card.Margin = new Thickness(0, 10, 0, 0);
            Children.Add(card);

            size.SelectionChanged += delegate { Update(); };
            grade.SelectionChanged += delegate { Update(); };
            foreach (var box in new[] { safety, count, friction }) box.TextChanged += delegate { Update(); };
            Update();
        }

        private static TextBlock Value(string name)
        {
            var text = Ui.Text("", 22, DesignUi.Paper, true);
            AutomationProperties.SetName(text, name);
            return text;
        }

        private static Border Tile(string title, TextBlock value, string caption)
        {
            var body = new StackPanel();
            body.Children.Add(Ui.Text(title, 12, DesignUi.Muted));
            body.Children.Add(value);
            var note = Ui.Text(caption, 11, DesignUi.Muted);
            note.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(note);
            return DesignUi.Card(body, 12);
        }

        private static void Place(Grid grid, UIElement element, int row, int column)
        {
            Grid.SetRow(element, row);
            Grid.SetColumn(element, column);
            grid.Children.Add(element);
        }

        private void Update()
        {
            if (size.SelectedIndex < 0 || grade.SelectedIndex < 0) return;
            try
            {
                var n = DesignUi.Read(count);
                if (n != Decimal.Truncate(n)) throw new PlannerInputException("볼트 수는 정수로 입력하세요.");
                var d = BoltStrength.Sizes[size.SelectedIndex];
                var g = BoltStrength.Grades[grade.SelectedIndex];
                var r = BoltStrength.Evaluate(d, g, DesignUi.Read(safety), (int)n, DesignUi.Read(friction));
                allow.Text = BoltStrength.Kgf(r.AllowN);
                yieldLoad.Text = BoltStrength.Kgf(r.YieldN);
                ultimate.Text = BoltStrength.Kgf(r.TensileN);
                shear.Text = BoltStrength.Kgf(r.ShearN);
                torque.Text = DesignUi.F(r.TorqueNm, "#,0") + " N·m  (" + DesignUi.F(r.TorqueNm / BoltStrength.Gravity, "#,0.0") + " kgf·m)";
                detail.Text = "M" + d + " × P" + DesignUi.F(r.Pitch) + " · 응력 단면적 " + DesignUi.F(r.StressArea, "0.##") + " mm²" +
                    (n > 1 ? " · 볼트 " + n + "개 합계" : "") + " · " + BoltStrength.Kn(r.AllowN) + " 허용\n" +
                    "토크는 항복의 70% 체결력 기준 · 체결력 " + BoltStrength.Kgf(r.PreloadN) + "/개\n" +
                    "편심·충격·반복 하중, 피체결물·나사 맞물림 길이는 따로 검토하세요.";
                problem.Text = String.Join("\n", r.Notes);
                problem.Foreground = d > g.MaxSize ? Ui.Warning : DesignUi.Muted;
            }
            catch (PlannerInputException e)
            {
                allow.Text = yieldLoad.Text = ultimate.Text = shear.Text = torque.Text = "—";
                detail.Text = "";
                problem.Text = e.Message;
                problem.Foreground = Ui.Warning;
            }
        }
    }
}
