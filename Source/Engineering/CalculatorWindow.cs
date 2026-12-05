using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class CalculatorWindow : Window
    {
        private readonly TabControl tabs;
        private readonly TabItem feederTab;
        private readonly LoadDashboard feeder;
        private readonly VoltageDropPanel drop;
        internal CalculatorWindow() : this(null) {}
        internal CalculatorWindow(string circuitWorksheet)
        {
            Title = "CtrlDesk · 전장 계산기";
            var work = SystemParameters.WorkArea;
            Width = Math.Min(900, work.Width);
            Height = Math.Min(860, work.Height);
            MinWidth = Math.Min(600, Width);
            MinHeight = Math.Min(390, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = DesignUi.Back;
            FontFamily = Ui.Typeface;
            UseLayoutRounding = true;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            tabs = new TabControl { Background = DesignUi.Back, BorderThickness = new Thickness(0), Padding = new Thickness(0),
                Margin = new Thickness(16, 12, 16, 10), ItemContainerStyle = TabStyle() };
            drop = new VoltageDropPanel();
            var dropTab = Tab("전압강하", drop);
            feeder = new LoadDashboard(delegate(FeederResult result) {
                drop.FromFeeder(result); tabs.SelectedItem = dropTab;
            });
            var circuits = new CircuitDesk(delegate(Circuit phase, decimal volts, decimal amps, decimal pf, decimal? trip) {
                drop.FromCircuit(phase, volts, amps, pf, trip, "회로 전류"); tabs.SelectedItem = dropTab;
            }, circuitWorksheet);
            var capacityTab = Tab("용량 검토", new CapacityReviewPanel());
            tabs.Items.Add(capacityTab);
            var circuitTab = Tab("회로 전류", circuits);
            tabs.Items.Add(circuitTab);
            feederTab = Tab("부하 산정", feeder);
            tabs.Items.Add(feederTab);
            tabs.Items.Add(dropTab);
            tabs.Items.Add(Tab("케이블 선정", new CableSizePanel()));
            tabs.Items.Add(Tab("SQ ↔ AWG", new WireConverter()));
            tabs.Items.Add(Tab("볼트 강도", new BoltPanel()));
            tabs.Items.Add(Tab("일반 계산", new ArithmeticPad()));
            tabs.SelectedItem = circuitWorksheet != null ? circuitTab : capacityTab;
            Content = tabs;
        }

        internal void FromDesktop(FeederScenario values)
        {
            feeder.ApplyScenario(values);
            drop.SetSpan(values.Length,values.DropLimit);
            tabs.SelectedItem=feederTab;
        }

        private static TabItem Tab(string title, UIElement view)
        {
            var scroll = new ScrollViewer { Content = view, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                FontWeight=FontWeights.Normal, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 12, 0, 0) };
            return new TabItem { Header = title, Content = scroll };
        }

        private static Style TabStyle()
        {
            var style = new Style(typeof(TabItem));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Ui.Dim));
            style.Setters.Add(new Setter(Control.BackgroundProperty, DesignUi.Back));
            style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
            var frame = new FrameworkElementFactory(typeof(Border), "TabFrame");
            frame.SetBinding(Border.BackgroundProperty, Ui.FromParent("Background"));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            frame.SetValue(Border.PaddingProperty, new Thickness(12, 8, 12, 8));
            var header = new FrameworkElementFactory(typeof(ContentPresenter));
            header.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            frame.AppendChild(header);
            var template = new ControlTemplate(typeof(TabItem)) { VisualTree = frame };
            var active = new Trigger { Property = TabItem.IsSelectedProperty, Value = true };
            active.Setters.Add(new Setter(Control.BackgroundProperty, DesignUi.BluePanel));
            active.Setters.Add(new Setter(Control.ForegroundProperty, DesignUi.Paper));
            active.Setters.Add(new Setter(Control.FontWeightProperty, FontWeights.Bold));
            template.Triggers.Add(active);
            var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1), "TabFrame"));
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, Ui.Accent, "TabFrame"));
            template.Triggers.Add(focus);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }
    }

    internal static class CalculatorUi
    {
        internal static TextBox Input(string name, string value)
        {
            var box = new TextBox { Text = value, Foreground = Ui.Ink, Background = Ui.Raised, CaretBrush = Ui.Accent,
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(8, 2, 8, 2),
                Height = 33, FontSize = 14, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 256 };
            AutomationProperties.SetName(box, name);
            return box;
        }

        internal static ComboBox Choice(string name, int selected, params string[] values)
        {
            var box = new ComboBox { FontSize = 13, Height = 33, VerticalContentAlignment = VerticalAlignment.Center,
                Template=DesignUi.ComboSkin, ItemContainerStyle=DesignUi.ComboItem,
                Padding = new Thickness(6, 2, 5, 2), ItemsSource = values, SelectedIndex = selected };
            AutomationProperties.SetName(box, name);
            return box;
        }

        private static readonly ControlTemplate EditableTemplate=(ControlTemplate)System.Windows.Markup.XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
                <Grid><Border Background='#252E33' BorderBrush='#546268' BorderThickness='1' CornerRadius='3'/>
                  <TextBox x:Name='PART_EditableTextBox' Margin='7,1,31,1' Padding='0' VerticalContentAlignment='Center' Background='Transparent' BorderThickness='0' Foreground='#EFF3F9' CaretBrush='#A1EBD8'/>
                  <ToggleButton Content='▾' Foreground='#E8EDF1' Background='#313B40' BorderThickness='0' Focusable='False' HorizontalAlignment='Right' Width='25' Margin='1' ClickMode='Press' IsChecked='{Binding IsDropDownOpen,RelativeSource={RelativeSource TemplatedParent},Mode=TwoWay}'/>
                  <Popup Name='PART_Popup' Placement='Bottom' AllowsTransparency='True' IsOpen='{TemplateBinding IsDropDownOpen}' Focusable='False'>
                    <Border MinWidth='{Binding ActualWidth,RelativeSource={RelativeSource TemplatedParent}}' MaxHeight='200' Background='#222A30' BorderBrush='#546268' BorderThickness='1'>
                      <ScrollViewer><ItemsPresenter/></ScrollViewer></Border></Popup></Grid></ControlTemplate>");
        internal static ComboBox EditableChoice(string name)
        {
            var box=new ComboBox {IsEditable=true,Height=32,FontSize=13,Template=EditableTemplate,ItemContainerStyle=DesignUi.ComboItem};
            AutomationProperties.SetName(box,name);
            return box;
        }

        internal static StackPanel Field(string name, UIElement content)
        {
            var field = new StackPanel();
            var label = Ui.Text(name, 12, Ui.Dim);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 0, 0, 4);
            field.Children.Add(label);
            field.Children.Add(content);
            return field;
        }

        internal static Grid Row(params UIElement[] fields)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 9) };
            for (var i = 0; i < fields.Length; i++)
            {
                if (i > 0) row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(9) });
                row.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(fields[i], i * 2);
                row.Children.Add(fields[i]);
            }
            return row;
        }

        internal static TextBlock Paragraph(string text, double size, Brush ink)
        {
            var label = Ui.Text(text, size, ink);
            label.TextWrapping = TextWrapping.Wrap;
            label.Margin = new Thickness(0, 4, 0, 4);
            return label;
        }
    }

    internal sealed class ArithmeticPad : StackPanel
    {
        private readonly TextBox expression;
        private readonly TextBlock result, problem;
        private bool evaluated;

        internal ArithmeticPad()
        {
            expression = CalculatorUi.Input("계산식", "");
            expression.FontSize = 17;
            expression.Height = 40;
            Children.Add(CalculatorUi.Field("계산식", expression));
            result = Ui.Text("0", 32, Ui.Ink, true);
            result.TextAlignment = TextAlignment.Right;
            result.TextWrapping = TextWrapping.Wrap;
            result.Margin = new Thickness(0, 8, 3, 8);
            problem = CalculatorUi.Paragraph("", 12, Ui.Warning);
            Children.Add(result);
            Children.Add(problem);
            problem.Visibility = Visibility.Collapsed;
            var keys = new UniformGrid { Columns = 4 };
            foreach (var key in new[] { "C", "(", ")", "⌫", "7", "8", "9", "÷", "4", "5", "6", "×",
                "1", "2", "3", "−", "0", ".", "%", "+" })
            {
                var symbol = key;
                var button = Ui.Button(symbol, delegate { Press(symbol); }, Ui.Raised, Char.IsDigit(symbol[0]) ? Ui.Ink : Ui.Accent);
                button.Height = 43;
                button.FontSize = 18;
                button.Margin = new Thickness(2);
                keys.Children.Add(button);
            }
            Children.Add(keys);
            var equals = Ui.Button("=", delegate { Calculate(); }, Ui.Accent, Ui.AccentInk);
            equals.FontSize = 20;
            equals.Height = 43;
            equals.Margin = new Thickness(2, 3, 2, 0);
            Children.Add(equals);
            expression.TextChanged += delegate { evaluated = false; Preview(); };
            expression.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { e.Handled = true; Calculate(); }
                else if (e.Key == Key.Escape) { e.Handled = true; Press("C"); }
            };
            expression.PreviewTextInput += delegate(object sender, TextCompositionEventArgs e)
            {
                if (e.Text == "=") { e.Handled = true; Calculate(); }
                else if (evaluated && IsOperator(e.Text)) expression.Select(expression.Text.Length, 0);
            };
        }

        internal void FocusExpression() { expression.Focus(); }

        private static bool IsOperator(string symbol)
        {
            return symbol.Length == 1 && "+-−*/×÷%xX".IndexOf(symbol[0]) >= 0;
        }

        private void Press(string key)
        {
            expression.Focus();
            if (key == "C") { expression.Clear(); return; }
            if (evaluated && IsOperator(key)) expression.Select(expression.Text.Length, 0);
            var start = expression.SelectionStart;
            var length = expression.SelectionLength;
            if (key == "⌫" && length == 0 && start > 0) { start--; length = 1; }
            expression.Select(start, length);
            string inserted = key == "⌫" ? "" : key;
            if (expression.Text.Length - length + inserted.Length > expression.MaxLength) return;
            expression.SelectedText = inserted;
            expression.Select(start + inserted.Length, 0);
        }

        private static string Answer(string text)
        {
            return DeskCalculator.Evaluate(text).ToString("0.############################", CultureInfo.InvariantCulture);
        }

        private void Preview()
        {
            problem.Visibility = Visibility.Collapsed;
            try { result.Text = String.IsNullOrWhiteSpace(expression.Text) ? "0" : Answer(expression.Text); }
            catch (PlannerInputException) { result.Text = "…"; }
        }

        private void Calculate()
        {
            try
            {
                var answer = Answer(expression.Text);
                expression.Text = answer;
                result.Text = answer;
                expression.Focus();
                expression.SelectAll();
                evaluated = true;
            }
            catch (PlannerInputException e)
            {
                result.Text = "…";
                problem.Text = e.Message;
                problem.Visibility = Visibility.Visible;
            }
        }
    }

    internal sealed class WireConverter : StackPanel
    {
        private readonly TextBox gauge, area;
        private readonly TextBlock result;
        private readonly ListBox table;
        private bool updating;

        internal WireConverter()
        {
            var heading = DesignUi.Title("SQ ↔ AWG");
            heading.FontSize = 20;
            heading.Margin = new Thickness(0, 0, 0, 8);
            Children.Add(heading);
            gauge = CalculatorUi.Input("AWG 호수", "18");
            area = CalculatorUi.Input("단면적 SQ", "");
            Children.Add(CalculatorUi.Row(CalculatorUi.Field("AWG 호수", gauge), CalculatorUi.Field("단면적 (SQ · mm²)", area)));
            result = CalculatorUi.Paragraph("", 14, Ui.Accent);
            result.MinHeight = 38;
            Children.Add(result);
            Children.Add(CalculatorUi.Paragraph("도체 단면적 규격표", 13, Ui.Dim));
            table = new ListBox { Background = Ui.Surface, BorderBrush = Ui.Line, Height = 280,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ScrollViewer.SetHorizontalScrollBarVisibility(table, ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(table, "AWG별 단면적 표");
            for (var n = WireGauge.Largest; n <= WireGauge.Smallest; n++)
            {
                var line = CalculatorUi.Row(Ui.Text(WireGauge.GaugeLabel(n), 13, Ui.Ink), Ui.Text(WireGauge.AreaLabel(n) + " SQ", 13, Ui.Dim));
                line.Margin = new Thickness(6, 2, 4, 2);
                var item = new ListBoxItem { Content = line, Tag = n, Background = Ui.Surface };
                AutomationProperties.SetName(item, WireGauge.GaugeLabel(n) + " · " + WireGauge.AreaLabel(n) + " SQ");
                table.Items.Add(item);
            }
            Children.Add(table);
            table.SelectionChanged += delegate
            {
                if (updating || table.SelectedIndex < 0) return;
                var n = (int)((ListBoxItem)table.SelectedItem).Tag;
                gauge.Text = WireGauge.GaugeLabel(n).Split(' ')[0];
                Update(true);
            };
            gauge.TextChanged += delegate { Update(true); };
            area.TextChanged += delegate { Update(false); };
            Loaded += delegate { if (table.SelectedItem != null) table.ScrollIntoView(table.SelectedItem); };
            Update(true);
        }

        private void Update(bool fromGauge)
        {
            if (updating) return;
            updating = true;
            var input = fromGauge ? gauge : area;
            var other = fromGauge ? area : gauge;
            try
            {
                result.Foreground = Ui.Accent;
                if (String.IsNullOrWhiteSpace(input.Text))
                {
                    other.Clear();
                    result.Text = "";
                    table.SelectedIndex = -1;
                    return;
                }
                int smaller, larger;
                if (fromGauge) smaller = larger = WireGauge.ParseGauge(input.Text);
                else WireGauge.Bracket(input.Text, out smaller, out larger);
                if (fromGauge) area.Text = WireGauge.AreaLabel(smaller);
                else gauge.Text = smaller == larger ? WireGauge.GaugeLabel(smaller).Split(' ')[0] :
                    WireGauge.GaugeLabel(smaller).Split(' ')[0] + " ~ " + WireGauge.GaugeLabel(larger).Split(' ')[0];
                result.Text = smaller == larger ? WireGauge.GaugeLabel(smaller) + " ≈ " + WireGauge.AreaLabel(smaller) + " SQ" :
                    "양옆 규격  " + WireGauge.GaugeLabel(smaller) + " (" + WireGauge.AreaLabel(smaller) + " SQ) · " +
                    WireGauge.GaugeLabel(larger) + " (" + WireGauge.AreaLabel(larger) + " SQ)";
                table.SelectedIndex = smaller == larger ? smaller - WireGauge.Largest : -1;
                table.ScrollIntoView(table.Items[smaller - WireGauge.Largest]);
            }
            catch (PlannerInputException e) { other.Clear(); result.Text = e.Message; result.Foreground = Ui.Warning; table.SelectedIndex = -1; }
            finally { updating = false; }
        }
    }
}
