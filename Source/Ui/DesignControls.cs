using System;
using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace CtrlDesk
{
    internal static class DesignUi
    {
        internal static readonly Brush Back = Paint(24,27,33), Panel = Paint(33,38,47), Inset = Paint(22,26,32),
            Edge = Paint(63,71,85), Muted = Paint(170,181,197), Paper = Paint(239,243,249),
            Blue = Paint(153,196,255), BluePanel = Paint(39,64,105), Mint = Paint(141,221,198);
        internal static readonly FontFamily Digits = new FontFamily("Segoe UI");

        internal static Brush Paint(byte r, byte g, byte b)
        { var brush = new SolidColorBrush(Color.FromRgb(r,g,b)); brush.Freeze(); return brush; }
        internal static string F(decimal value, string format = "0.##") { return value.ToString(format, CultureInfo.InvariantCulture); }
        internal static decimal Read(TextBox box)
        {
            decimal value;
            if (!Decimal.TryParse(box.Text.Trim().Normalize(NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture, out value))
                throw new PlannerInputException(AutomationProperties.GetName(box) + " 값을 숫자로 입력하세요.");
            return value;
        }

        internal static TextBox Box(string title, string value)
        {
            var box = CalculatorUi.Input(title, value);
            box.Background = Inset;
            box.Foreground = Paper;
            box.BorderBrush = Edge;
            box.FontFamily = Digits;
            box.FontSize = 14;
            box.Height = 29;
            box.MaxLength = 32;
            box.GotKeyboardFocus += delegate { box.SelectAll(); };
            return box;
        }
        internal static Border Card(UIElement child, int padding = 14)
        { return new Border { Child = child, Padding = new Thickness(padding), Background = Panel, CornerRadius = new CornerRadius(10) }; }
        internal static TextBlock Hint(string text)
        { var t = Ui.Text(text, 12, Muted); t.TextWrapping = TextWrapping.Wrap; return t; }
        internal static TextBlock Title(string text)
        { return Ui.Text(text, 23, Paper, true); }
        internal static DockPanel Heading(string title, UIElement action)
        {
            var row = new DockPanel { LastChildFill = true };
            if (action != null) { DockPanel.SetDock(action, Dock.Right); row.Children.Add(action); }
            row.Children.Add(Ui.Text(title,15,Paper,true));
            return row;
        }
        internal static Grid Columns(UIElement left, UIElement right, int gap = 18)
        {
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.Children.Add(left);
            Grid.SetColumn(right,2);
            row.Children.Add(right);
            return row;
        }
        // Reference values (safety factor, power factor, drop limit, ...) start locked so a stray keystroke cannot change a
        // design basis. The padlock beside the box unlocks it; clicking it again locks the edited value.
        internal static DockPanel Locked(TextBox box)
        {
            var row = new DockPanel { LastChildFill = true };
            var key = LockButton(delegate(bool locked) { Lock(box, locked); });
            key.Margin = new Thickness(4, 0, 0, 0);
            key.Height = box.Height;
            DockPanel.SetDock(key, Dock.Right);
            row.Children.Add(key);
            row.Children.Add(box);
            AutomationProperties.SetName(key, AutomationProperties.GetName(box) + " 잠금");
            Lock(box, true);
            return row;
        }

        internal static void Lock(TextBox box, bool locked)
        {
            box.IsReadOnly = locked;
            box.Foreground = locked ? Muted : Paper;
            box.Background = locked ? Back : Inset;
            box.BorderBrush = locked ? Panel : Edge;
            box.Cursor = locked ? Cursors.Arrow : null;
            box.ToolTip = locked ? "기준값 잠금 · 옆 자물쇠를 눌러야 고칠 수 있어요" : null;
            if (!locked && box.IsLoaded) { box.Focus(); box.SelectAll(); }
        }

        internal static Button LockButton(Action<bool> apply)
        {
            var locked = true;
            Button key = null;
            key = Ui.Button(Glyph(true), delegate
            {
                locked = !locked; key.Content = Glyph(locked);
                key.Foreground = locked ? Muted : Blue;
                key.ToolTip = locked ? "잠금 해제하고 수정" : "다시 잠그기";
                apply(locked);
            }, Inset, Muted);
            key.FontFamily = new FontFamily("Segoe MDL2 Assets, Segoe UI Symbol");
            key.FontSize = 12;
            key.Width = 29;
            key.Padding = new Thickness(0);
            key.ToolTip = "잠금 해제하고 수정";
            return key;
        }

        private static string Glyph(bool locked) { return locked ? "\uE72E" : "\uE785"; }

        internal static Button Action(string title, RoutedEventHandler click)
        { var b=Ui.Button(title,click,BluePanel,Paper); b.FontSize=12; b.Padding=new Thickness(10,5,10,5); return b; }

        internal static readonly ControlTemplate ComboSkin = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>
              <Grid><ToggleButton x:Name='Switch' Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, RelativeSource={RelativeSource TemplatedParent}, Mode=TwoWay}'>
                <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'><Border x:Name='Frame' Background='#171B22' BorderBrush='#414B59' BorderThickness='1' CornerRadius='4'/>
                  <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='Frame' Property='BorderBrush' Value='#8DB6EE'/></Trigger></ControlTemplate.Triggers>
                </ControlTemplate></ToggleButton.Template></ToggleButton>
                <TextBlock Text='{Binding SelectionBoxItem, RelativeSource={RelativeSource TemplatedParent}}' Margin='8,0,24,0' VerticalAlignment='Center'
                  TextTrimming='CharacterEllipsis' Foreground='#EFF3F9' IsHitTestVisible='False'/>
                <Path HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,9,0' Data='M0,0 L4,4 L8,0' Stroke='#ADBDD1' StrokeThickness='1.3' IsHitTestVisible='False'/>
                <Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='None'>
                  <Border Background='#21262F' BorderBrush='#546074' BorderThickness='1' Padding='2' MinWidth='{Binding ActualWidth, ElementName=Switch}'>
                    <ScrollViewer MaxHeight='270' CanContentScroll='True'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer></Border>
                </Popup></Grid></ControlTemplate>");
        internal static readonly Style ComboItem = (Style)XamlReader.Parse(
            @"<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBoxItem'>
              <Setter Property='Foreground' Value='#EFF3F9'/><Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
                <Border x:Name='B' Background='Transparent' CornerRadius='3' Padding='7,5'><ContentPresenter/></Border>
                <ControlTemplate.Triggers><Trigger Property='IsSelected' Value='True'><Setter TargetName='B' Property='Background' Value='#284768'/></Trigger>
                  <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='B' Property='Background' Value='#38495C'/></Trigger></ControlTemplate.Triggers>
              </ControlTemplate></Setter.Value></Setter></Style>");

        internal static readonly ControlTemplate SliderSkin = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>
              <Grid Background='Transparent' Height='22'>
                <Track x:Name='PART_Track' VerticalAlignment='Center' Height='18'>
                  <Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'>
                    <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='3' Background='#83B5F3' CornerRadius='1.5'/></ControlTemplate></RepeatButton.Template>
                  </RepeatButton></Track.DecreaseRepeatButton>
                  <Track.Thumb><Thumb Width='12' Height='18'><Thumb.Template><ControlTemplate TargetType='Thumb'>
                    <Border Width='10' Height='16' Background='#E1EDFD' CornerRadius='4'/></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>
                  <Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'>
                    <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Height='3' Background='#495363' CornerRadius='1.5'/></ControlTemplate></RepeatButton.Template>
                  </RepeatButton></Track.IncreaseRepeatButton>
                </Track>
              </Grid></ControlTemplate>");
    }

    internal sealed class ChoiceStrip : StackPanel
    {
        private readonly RadioButton[] buttons;
        internal event Action Changed;
        internal int Selected { get { return Array.FindIndex(buttons, b => b.IsChecked == true); }
            set { if (value >= 0 && value < buttons.Length) buttons[value].IsChecked = true; } }
        private static readonly ControlTemplate Skin = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='RadioButton'>
              <Border x:Name='B' CornerRadius='6' Background='#191D24' BorderBrush='#424B59' BorderThickness='1' Padding='{TemplateBinding Padding}'>
                <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
              <ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='#284768'/>
                <Setter TargetName='B' Property='BorderBrush' Value='#8DB6EE'/><Setter Property='Foreground' Value='#F2F7FD'/></Trigger>
                <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='White'/></Trigger>
              </ControlTemplate.Triggers></ControlTemplate>");
        internal ChoiceStrip(int selected, params string[] captions)
        {
            Orientation = Orientation.Horizontal;
            buttons = new RadioButton[captions.Length];
            var group=Guid.NewGuid().ToString("N");
            for (int i=0; i<captions.Length; i++)
            {
                var b=new RadioButton { Content=captions[i], GroupName=group, Template=Skin, Foreground=DesignUi.Muted,
                    FontSize=12, Padding=new Thickness(9,4,9,4), Margin=new Thickness(0,0,4,0), Cursor=Cursors.Hand };
                buttons[i]=b;
                Children.Add(b);
                b.Checked+=delegate { if (Changed!=null) Changed(); };
            }
            Selected=selected;
        }
    }

    internal sealed class DesignDial : StackPanel
    {
        internal readonly TextBox Entry;
        internal readonly Slider Slider;
        internal readonly TextBlock Unit;
        internal event Action Changed;
        private bool syncing;
        internal DesignDial(string label, string unit, decimal initial, decimal minimum, decimal maximum, decimal step)
        {
            var head=new DockPanel();
            var valueRow=new StackPanel { Orientation=Orientation.Horizontal };
            Entry=DesignUi.Box(label,DesignUi.F(initial));
            Entry.Width=62;
            Entry.Height=25;
            Entry.TextAlignment=TextAlignment.Right;
            Entry.Padding=new Thickness(3,0,5,0);
            Unit=Ui.Text(unit,11,DesignUi.Muted);
            Unit.Margin=new Thickness(4,0,0,0);
            valueRow.Children.Add(Entry);
            valueRow.Children.Add(Unit);
            DockPanel.SetDock(valueRow,Dock.Right);
            head.Children.Add(valueRow);
            head.Children.Add(Ui.Text(label,12,DesignUi.Paper,true));
            Children.Add(head);
            Slider=new Slider { Minimum=(double)minimum, Maximum=(double)maximum, Value=(double)initial, SmallChange=(double)step,
                LargeChange=(double)step * 10, TickFrequency=(double)step, IsSnapToTickEnabled=true, IsMoveToPointEnabled=true,
                Template=DesignUi.SliderSkin, Margin=new Thickness(0,2,0,0), Height=22 };
            AutomationProperties.SetName(Slider,label+" 슬라이더");
            Children.Add(Slider);
            Slider.ValueChanged+=delegate {
                if (syncing) return;
                syncing=true;
                Entry.Text=DesignUi.F((decimal)Slider.Value,"0.####");
                syncing=false;
                Notify();
            };
            Entry.TextChanged+=delegate {
                if (syncing) return;
                decimal n;
                if (Decimal.TryParse(Entry.Text.Trim().Normalize(NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,out n))
                { syncing=true; Slider.Value=Math.Min(Slider.Maximum,Math.Max(Slider.Minimum,(double)n)); syncing=false; }
                Notify();
            };
        }
        private void Notify() { if (Changed!=null) Changed(); }

        // Locks the value as a design basis: the box and slider stay read-only until the padlock is clicked.
        internal DesignDial Locked()
        {
            var valueRow = (StackPanel)Entry.Parent;
            var key = DesignUi.LockButton(delegate(bool locked) { DesignUi.Lock(Entry, locked); Slider.IsEnabled = !locked; });
            key.Height = Entry.Height;
            key.Width = 25;
            key.Margin = new Thickness(4, 0, 0, 0);
            AutomationProperties.SetName(key, AutomationProperties.GetName(Entry) + " 잠금");
            valueRow.Children.Add(key);
            DesignUi.Lock(Entry, true);
            Slider.IsEnabled = false;
            return this;
        }
    }
}
