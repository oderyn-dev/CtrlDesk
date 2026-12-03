using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

namespace WorkCalendar
{
    // The AI assistant as a heads-up display: a dark glass panel with a live status strip, a slowly turning core while it
    // waits, bracketed panels for each message, and one composer at the bottom. What leaves the PC is still shown on the
    // first remote send and stays one click away on every sent message.
    internal sealed class AiAnswerWindow : Window
    {
        private static readonly Brush Deep = Solid(255, 4, 9, 16);
        private static readonly Brush Glass = Solid(200, 10, 26, 40);
        private static readonly Brush GlassHigh = Solid(225, 14, 36, 54);
        private static readonly Brush Edge = Solid(255, 30, 70, 92);
        private static readonly Brush Cyan = Solid(255, 79, 227, 255);
        private static readonly Brush CyanSoft = Solid(255, 52, 150, 180);
        private static readonly Brush CyanWash = Solid(40, 79, 227, 255);
        private static readonly Brush Bright = Solid(255, 230, 246, 255);
        private static readonly Brush Muted = Solid(255, 143, 179, 198);
        private static readonly Brush Amber = Solid(255, 255, 193, 99);
        private static readonly Brush Online = Solid(255, 92, 242, 166);
        private static readonly FontFamily Mono = new FontFamily("Consolas");

        private readonly AiAssistant service;
        private readonly List<ChatTurn> history = new List<ChatTurn>();
        private readonly StackPanel transcript = new StackPanel();
        private readonly ScrollViewer scroller;
        private readonly TextBox question, document, preview;
        private readonly TextBlock status, previewTitle, hint, emptyNote, telemetry, linkState;
        private readonly Ellipse linkDot;
        private readonly Button send, stop, sendPreview;
        private readonly ChoiceStrip task, provider;
        private readonly CheckBox thisWeek, nextWeek, openTasks, skipPreview;
        private readonly FrameworkElement documentField, composer, suggestions;
        private readonly Border composerFrame;
        private readonly FrameworkElement previewPanel;
        private readonly FrameworkElement empty;
        private readonly DispatcherTimer clock;
        private CancellationTokenSource active;
        private ChatTurn pending;

        private static readonly ControlTemplate Pill = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
              <Border x:Name='B' CornerRadius='2' Background='Transparent' BorderBrush='#1E465C' BorderThickness='1' Padding='8,2,10,3'>
                <StackPanel Orientation='Horizontal'>
                  <TextBlock x:Name='M' Text='&#xE710;' FontFamily='Segoe MDL2 Assets' FontSize='9' Margin='0,1,6,0' VerticalAlignment='Center'/>
                  <ContentPresenter VerticalAlignment='Center'/></StackPanel></Border>
              <ControlTemplate.Triggers>
                <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='#1A4FE3FF'/>
                  <Setter TargetName='B' Property='BorderBrush' Value='#4FE3FF'/><Setter TargetName='M' Property='Text' Value='&#xE73E;'/>
                  <Setter Property='Foreground' Value='#E6F6FF'/></Trigger>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#4FE3FF'/></Trigger>
                <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='White'/></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
              </ControlTemplate.Triggers></ControlTemplate>");

        internal AiAnswerWindow(AiAssistant service, QueryMode mode)
        {
            this.service = service;
            Title = "CtrlDesk · AI 비서";
            var work = SystemParameters.WorkArea;
            Width = Math.Min(700, work.Width); Height = Math.Min(800, work.Height);
            MinWidth = Math.Min(460, Width); MinHeight = Math.Min(460, Height);
            Background = Deep; FontFamily = Ui.Typeface; Foreground = Bright;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Ui.UseSoftwareRendering(this);
            // Own title bar in the same glass as the rest, while Windows keeps snapping, resizing and the caption buttons' behaviour.
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 46, ResizeBorderThickness = new Thickness(6),
                GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false });

            var root = new Grid();
            root.Children.Add(new Border { Background = Backdrop() });
            root.Children.Add(new Border { Background = GridLines(), Opacity = 0.55, IsHitTestVisible = false });
            root.Children.Add(new Border { BorderBrush = Edge, BorderThickness = new Thickness(1), IsHitTestVisible = false });

            var layout = new DockPanel();
            root.Children.Add(layout);

            // Title bar: identity and link state on the left, mode switches and window buttons on the right.
            var bar = new DockPanel { Height = 46, Margin = new Thickness(14, 0, 4, 0) };
            var close = Caption("", "닫기", delegate { Close(); });
            var maximize = Caption("", "최대화", delegate { WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized; });
            var minimize = Caption("", "최소화", delegate { WindowState = WindowState.Minimized; });
            var setup = Caption("", "연결 설정", delegate { service.OpenSettings(Provider == QueryMode.Ollama); });
            var fresh = Caption("", "새 대화", delegate { Reset(); });
            foreach (var b in new[] { close, maximize, minimize }) { DockPanel.SetDock(b, Dock.Right); bar.Children.Add(b); }
            var divider = new Border { Width = 1, Height = 18, Background = Edge, Margin = new Thickness(4, 0, 4, 0) };
            DockPanel.SetDock(divider, Dock.Right); bar.Children.Add(divider);
            DockPanel.SetDock(setup, Dock.Right); bar.Children.Add(setup);
            DockPanel.SetDock(fresh, Dock.Right); bar.Children.Add(fresh);
            var identity = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(Core(22, false));
            var name = new TextBlock { Text = "CTRLDESK", FontFamily = Mono, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Bright,
                Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            var core = new TextBlock { Text = " AI CORE", FontFamily = Mono, FontSize = 14, Foreground = Cyan, VerticalAlignment = VerticalAlignment.Center };
            identity.Children.Add(name); identity.Children.Add(core);
            var link = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            linkDot = new Ellipse { Width = 7, Height = 7, Fill = Online, Margin = new Thickness(0, 1, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            linkDot.Effect = new DropShadowEffect { Color = Colors.LimeGreen, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.8 };
            Pulse(linkDot, 1.6);
            linkState = new TextBlock { FontFamily = Mono, FontSize = 11, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center };
            link.Children.Add(linkDot); link.Children.Add(linkState);
            identity.Children.Add(link);
            bar.Children.Add(identity);
            DockPanel.SetDock(bar, Dock.Top); layout.Children.Add(bar);

            // Status strip: mode switches on the left, live clocks and model on the right in a fixed-width face.
            var strip = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
            var pickers = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            provider = new ChoiceStrip(mode == QueryMode.Ollama ? 1 : 0, "Claude", "Ollama · 이 PC");
            provider.Margin = new Thickness(0, 6, 8, 6);
            task = new ChoiceStrip(0, "대화", "문서 검토");
            task.Margin = new Thickness(0, 6, 0, 6);
            pickers.Children.Add(provider); pickers.Children.Add(task);
            DockPanel.SetDock(pickers, Dock.Left); strip.Children.Add(pickers);
            telemetry = new TextBlock { FontFamily = Mono, FontSize = 11, Foreground = CyanSoft, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0) };
            strip.Children.Add(telemetry);
            var stripFrame = new Border { Child = strip, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 1), Background = Solid(120, 6, 16, 26) };
            DockPanel.SetDock(stripFrame, Dock.Top); layout.Children.Add(stripFrame);

            // Bottom: the first-send preview or the composer, then one status line.
            var bottom = new StackPanel { Margin = new Thickness(16, 8, 16, 12) };

            var previewBody = new StackPanel();
            previewTitle = new TextBlock { FontFamily = Mono, FontSize = 12, Foreground = Cyan, TextWrapping = TextWrapping.Wrap };
            previewBody.Children.Add(previewTitle);
            var previewNote = Ui.Text("처음 한 번만 확인해요. 아래 내용만 Anthropic으로 가고, 도면 파일·폴더·Google 인증 정보는 가지 않습니다.", 12, Muted);
            previewNote.TextWrapping = TextWrapping.Wrap; previewNote.Margin = new Thickness(0, 4, 0, 0);
            previewBody.Children.Add(previewNote);
            preview = Multiline("전송 미리보기", 90); preview.IsReadOnly = true; preview.MaxHeight = 170; preview.Margin = new Thickness(0, 8, 0, 0);
            preview.FontFamily = Mono; preview.FontSize = 12; preview.Foreground = Muted;
            previewBody.Children.Add(preview);
            var previewActions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            sendPreview = Ui.Button("전송", delegate { Confirm(); }, Cyan, Deep);
            sendPreview.FontWeight = FontWeights.SemiBold; sendPreview.Padding = new Thickness(16, 5, 16, 6);
            AutomationProperties.SetName(sendPreview, "미리보기 확인 후 보내기");
            var cancel = Ui.Button("취소", delegate { ClosePreview(); Say("보내지 않았어요. 질문은 그대로 남겨 뒀어요.", true); }, null, Muted);
            cancel.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(cancel, Dock.Right); previewActions.Children.Add(cancel);
            DockPanel.SetDock(sendPreview, Dock.Right); previewActions.Children.Add(sendPreview);
            skipPreview = new CheckBox { Content = "다음부터 바로 보내기", IsChecked = true, Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            skipPreview.ToolTip = "AI 연결 설정에서 다시 켤 수 있어요. 보낸 메시지마다 [보낸 내용]으로 확인할 수 있어요.";
            previewActions.Children.Add(skipPreview);
            previewBody.Children.Add(previewActions);
            previewPanel = Hud(previewBody, new Thickness(16, 12, 16, 12), GlassHigh, true);
            previewPanel.Visibility = Visibility.Collapsed;
            bottom.Children.Add(previewPanel);

            var box = new StackPanel();
            document = Multiline("현지 팀 문서 내용", 110);
            document.Background = Solid(160, 4, 12, 20); document.MaxHeight = 200;
            documentField = WithHint(document, "검토할 문서 내용을 여기에 붙여 넣으세요 · 텍스트, 엑셀 표 그대로");
            documentField.Visibility = Visibility.Collapsed; documentField.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(documentField);
            var line = new DockPanel();
            var prompt = new TextBlock { Text = "›", FontFamily = Mono, FontSize = 20, Foreground = Cyan, Margin = new Thickness(0, -3, 8, 0),
                VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(prompt, Dock.Left); line.Children.Add(prompt);
            question = Multiline("AI에 보낼 질문", 44);
            question.Background = Brushes.Transparent; question.BorderThickness = new Thickness(0); question.Padding = new Thickness(0, 2, 2, 4);
            question.FontSize = 14.5; question.MaxHeight = 180; question.MaxLength = 12000;
            question.PreviewKeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; Submit(Provider, question.Text); }
            };
            var questionField = WithHint(question, "명령하거나 물어보세요");
            hint = (TextBlock)((Grid)questionField).Children[0];
            line.Children.Add(questionField);
            box.Children.Add(line);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            send = Ui.Button("", delegate { Submit(Provider, question.Text); }, Cyan, Deep);
            send.Content = Ui.Icon("", 14, Deep); send.Width = 40; send.Height = 32; send.Padding = new Thickness(0);
            send.Effect = new DropShadowEffect { Color = Color.FromRgb(79, 227, 255), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.55 };
            send.ToolTip = "보내기 (Enter)"; AutomationProperties.SetName(send, "보내기");
            stop = Ui.Button("", delegate { if (active != null) active.Cancel(); }, Solid(255, 70, 40, 30));
            stop.Content = Ui.Icon("", 12, Amber); stop.Width = 40; stop.Height = 32; stop.Padding = new Thickness(0);
            stop.ToolTip = "중단"; AutomationProperties.SetName(stop, "중단");
            stop.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(send, Dock.Right); row.Children.Add(send);
            DockPanel.SetDock(stop, Dock.Right); row.Children.Add(stop);
            var scopes = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var scopeLabel = new TextBlock { Text = "CONTEXT", FontFamily = Mono, FontSize = 11, Foreground = CyanSoft, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = "질문과 함께 보낼 달력 범위" };
            thisWeek = Scope("이번 주", "이번 주 일정", true); nextWeek = Scope("다음 주", "다음 주 일정", false); openTasks = Scope("할 일", "미완료 할 일", true);
            scopes.Children.Add(scopeLabel);
            scopes.Children.Add(thisWeek); scopes.Children.Add(nextWeek); scopes.Children.Add(openTasks);
            row.Children.Add(scopes);
            box.Children.Add(row);
            composer = Hud(box, new Thickness(14, 12, 12, 10), Glass, false);
            composerFrame = (Border)((Grid)composer).Children[0];
            question.GotKeyboardFocus += delegate { composerFrame.BorderBrush = Cyan; composerFrame.Effect = Glow(0.35); };
            question.LostKeyboardFocus += delegate { composerFrame.BorderBrush = Edge; composerFrame.Effect = null; };
            bottom.Children.Add(composer);

            var foot = new DockPanel { Margin = new Thickness(2, 7, 2, 0) };
            var keys = new TextBlock { Text = "ENTER 전송 · SHIFT+ENTER 줄바꿈", FontFamily = Mono, FontSize = 11, Foreground = CyanSoft };
            DockPanel.SetDock(keys, Dock.Right); foot.Children.Add(keys);
            status = new TextBlock { FontSize = 11, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Ui.Typeface };
            AutomationProperties.SetName(status, "AI 상태");
            foot.Children.Add(status);
            bottom.Children.Add(foot);
            DockPanel.SetDock(bottom, Dock.Bottom); layout.Children.Add(bottom);

            // Idle screen: the turning core, a greeting and three starters.
            var welcome = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 470, Margin = new Thickness(0, 34, 0, 20) };
            var reactor = Core(132, true); reactor.HorizontalAlignment = HorizontalAlignment.Center;
            welcome.Children.Add(reactor);
            var ready = new TextBlock { Text = "SYSTEMS ONLINE", FontFamily = Mono, FontSize = 12, Foreground = Cyan, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 18, 0, 4) };
            welcome.Children.Add(ready);
            var hello = Ui.Text("준비됐습니다. 무엇을 할까요?", 20, Bright, true);
            hello.HorizontalAlignment = HorizontalAlignment.Center; hello.Margin = new Thickness(0, 0, 0, 6);
            welcome.Children.Add(hello);
            emptyNote = Ui.Text("", 12, Muted); emptyNote.TextWrapping = TextWrapping.Wrap; emptyNote.TextAlignment = TextAlignment.Center;
            emptyNote.Margin = new Thickness(0, 0, 0, 16);
            welcome.Children.Add(emptyNote);
            var starters = new StackPanel();
            var samples = new[] { "다음 주 일정을 현장별로 정리해줘", "이번 주 할 일 우선순위 정해줘", "아래 메일 내용으로 미팅 잡아줘:\n" };
            for (var i = 0; i < samples.Length; i++)
            {
                var text = samples[i];
                var caption = text.Split('\n')[0].TrimEnd(':');
                var label = new DockPanel();
                var number = new TextBlock { Text = (i + 1).ToString("00", CultureInfo.InvariantCulture), FontFamily = Mono, FontSize = 12, Foreground = Cyan,
                    Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                DockPanel.SetDock(number, Dock.Left); label.Children.Add(number);
                var arrow = Ui.Icon("", 10, CyanSoft); DockPanel.SetDock(arrow, Dock.Right); label.Children.Add(arrow);
                label.Children.Add(Ui.Text(caption, 13, Bright));
                var starter = Ui.Button("", delegate { question.Text = text; question.Focus(); question.CaretIndex = question.Text.Length; }, null);
                starter.Content = label; starter.HorizontalContentAlignment = HorizontalAlignment.Stretch; starter.Padding = new Thickness(14, 10, 12, 11);
                AutomationProperties.SetName(starter, caption);
                var card = Hud(starter, new Thickness(0), Glass, false);
                card.Margin = new Thickness(0, 0, 0, 7);
                starters.Children.Add(card);
            }
            suggestions = starters;
            welcome.Children.Add(starters);
            empty = welcome;
            transcript.Margin = new Thickness(18, 10, 18, 10);
            transcript.Children.Add(empty);
            scroller = new ScrollViewer { Content = transcript, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            layout.Children.Add(scroller);
            Content = root;

            task.Changed += delegate { SetMode(); SetPrompt(); };
            provider.Changed += delegate { service.Select(Provider); SetPrompt(); };
            SetMode(); SetPrompt();
            clock = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            clock.Tick += delegate { Telemetry(); };
            thisWeek.Click += delegate { Telemetry(); }; nextWeek.Click += delegate { Telemetry(); }; openTasks.Click += delegate { Telemetry(); };
            Telemetry(); clock.Start();
            Loaded += delegate { question.Focus(); };
            Closed += delegate { clock.Stop(); if (active != null) { active.Cancel(); active = null; } };
        }

        private QueryMode Provider { get { return provider.Selected == 1 ? QueryMode.Ollama : QueryMode.Claude; } }
        private bool Review { get { return task.Selected == 1; } }
        private string ModelName { get { return Provider == QueryMode.Claude ? service.Options.ClaudeModel : service.Options.LocalModel; } }

        private static Brush Solid(byte a, byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b)); brush.Freeze(); return brush;
        }

        private static Brush Backdrop()
        {
            var brush = new RadialGradientBrush { GradientOrigin = new Point(0.5, 0.25), Center = new Point(0.5, 0.25), RadiusX = 0.9, RadiusY = 0.75 };
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(12, 30, 46), 0));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(5, 12, 20), 0.6));
            brush.GradientStops.Add(new GradientStop(Color.FromRgb(3, 7, 12), 1));
            brush.Freeze();
            return brush;
        }

        // A faint 28 px blueprint grid behind everything.
        private static Brush GridLines()
        {
            var pen = new Pen(Solid(38, 79, 227, 255), 1);
            var lines = new GeometryGroup { Children = new GeometryCollection(new Geometry[] {
                new LineGeometry(new Point(0, 0), new Point(28, 0)), new LineGeometry(new Point(0, 0), new Point(0, 28)) }) };
            var drawing = new GeometryDrawing(null, pen, lines);
            var brush = new DrawingBrush(drawing) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, 28, 28), ViewportUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(0, 0, 28, 28), ViewboxUnits = BrushMappingMode.Absolute };
            brush.Freeze();
            return brush;
        }

        private static Effect Glow(double strength)
        {
            return new DropShadowEffect { Color = Color.FromRgb(79, 227, 255), BlurRadius = 18, ShadowDepth = 0, Opacity = strength };
        }

        // A glass panel with thin edges and bright corner brackets.
        private static FrameworkElement Hud(UIElement child, Thickness padding, Brush fill, bool lit)
        {
            var grid = new Grid();
            grid.Children.Add(new Border { Child = child, Background = fill, BorderBrush = lit ? CyanSoft : Edge, BorderThickness = new Thickness(1), Padding = padding });
            var corners = new[] { new Thickness(2, 2, 0, 0), new Thickness(0, 2, 2, 0), new Thickness(2, 0, 0, 2), new Thickness(0, 0, 2, 2) };
            for (var i = 0; i < 4; i++)
            {
                grid.Children.Add(new Border { Width = 10, Height = 10, BorderBrush = Cyan, BorderThickness = corners[i], IsHitTestVisible = false,
                    HorizontalAlignment = i % 2 == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                    VerticalAlignment = i < 2 ? VerticalAlignment.Top : VerticalAlignment.Bottom });
            }
            return grid;
        }

        // The turning core: dashed and segmented rings around a glowing centre. Large on the idle screen, small in the title bar and while thinking.
        private static FrameworkElement Core(double size, bool large)
        {
            var grid = new Grid { Width = size, Height = size };
            var outer = new Ellipse { Stroke = CyanSoft, StrokeThickness = large ? 1.5 : 1, StrokeDashArray = new DoubleCollection { 2, 3 } };
            var middle = new Ellipse { Margin = new Thickness(size * 0.14), Stroke = Cyan, StrokeThickness = large ? 3 : 1.5,
                StrokeDashArray = new DoubleCollection { large ? 9 : 5, large ? 5 : 3 }, Opacity = 0.85 };
            var inner = new Ellipse { Margin = new Thickness(size * 0.3), Stroke = Cyan, StrokeThickness = large ? 1.2 : 1, Opacity = 0.6 };
            var heart = new Ellipse { Margin = new Thickness(size * 0.4), Fill = new RadialGradientBrush(Color.FromRgb(210, 250, 255), Color.FromArgb(40, 79, 227, 255)) };
            heart.Effect = new DropShadowEffect { Color = Color.FromRgb(79, 227, 255), BlurRadius = large ? 30 : 8, ShadowDepth = 0, Opacity = 0.9 };
            foreach (var ring in new UIElement[] { outer, middle, inner, heart }) grid.Children.Add(ring);
            Spin(outer, large ? 40 : 30, false);
            Spin(middle, large ? 14 : 8, true);
            Pulse(heart, large ? 2.4 : 1.8);
            if (large)
            {
                for (var i = 0; i < 4; i++)
                {
                    var tick = new Rectangle { Width = 2, Height = 9, Fill = Cyan, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center,
                        RenderTransformOrigin = new Point(0.5, (size / 2 + 4) / 9), RenderTransform = new RotateTransform(i * 90), Margin = new Thickness(0, -4, 0, 0) };
                    grid.Children.Add(tick);
                }
            }
            return grid;
        }

        private static void Spin(UIElement element, double seconds, bool reverse)
        {
            var turn = new RotateTransform();
            element.RenderTransformOrigin = new Point(0.5, 0.5);
            element.RenderTransform = turn;
            turn.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, reverse ? -360 : 360, TimeSpan.FromSeconds(seconds))
            { RepeatBehavior = RepeatBehavior.Forever });
        }

        private static void Pulse(UIElement element, double seconds)
        {
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.45, TimeSpan.FromSeconds(seconds / 2))
            { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase() });
        }

        // Fades a new message in and lifts it a few pixels, so replies arrive rather than appear.
        private static void Arrive(FrameworkElement element)
        {
            var lift = new TranslateTransform(0, 10);
            element.RenderTransform = lift;
            element.Opacity = 0;
            var time = TimeSpan.FromMilliseconds(320);
            element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time));
            lift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }

        private static Button Caption(string glyph, string label, RoutedEventHandler click)
        {
            var button = Ui.IconButton(glyph, label, click);
            ((TextBlock)button.Content).Foreground = Muted; ((TextBlock)button.Content).FontSize = 12;
            button.Width = 38; button.Height = 34;
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            return button;
        }

        private void Telemetry()
        {
            var now = DateTime.Now;
            var korea = DateTime.UtcNow.AddHours(9);
            var scopes = new List<string>();
            if (!Review)
            {
                if (thisWeek.IsChecked == true) scopes.Add("이번 주");
                if (nextWeek.IsChecked == true) scopes.Add("다음 주");
                if (openTasks.IsChecked == true) scopes.Add("할 일");
            }
            else scopes.Add("문서");
            var turns = history.Count(t => t.Role == "user");
            telemetry.Text = "LOCAL " + now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  ·  KST " + korea.ToString("HH:mm", CultureInfo.InvariantCulture) +
                "  ·  CTX " + (scopes.Count == 0 ? "없음" : String.Join("+", scopes)) + "  ·  MSG " + turns.ToString("00", CultureInfo.InvariantCulture);
            telemetry.ToolTip = "이 PC 시각 · 한국 시각 · 함께 보낼 달력 범위 · 이번 대화의 질문 수";
        }

        private void SetMode()
        {
            documentField.Visibility = Review ? Visibility.Visible : Visibility.Collapsed;
            suggestions.Visibility = Review ? Visibility.Collapsed : Visibility.Visible;
            thisWeek.IsEnabled = nextWeek.IsEnabled = openTasks.IsEnabled = !Review;
            hint.Text = Review ? "확인하고 싶은 점이 있으면 적어 주세요 (선택)" : "명령하거나 물어보세요";
            emptyNote.Text = Review
                ? "현지 팀 문서를 붙여 넣으면 체크 포인트와 질문 목록으로 정리해요. 회사 보안(DRM) 파일은 내용을 복사해 붙여 넣으세요."
                : "켜 둔 CONTEXT 범위의 일정과 할 일이 질문과 함께 갑니다. 제안된 일정은 [등록]을 눌러야 달력에 들어가요.";
        }

        private void SetPrompt()
        {
            if (active != null) return;
            var ready = service.Ready(Provider);
            linkState.Text = ready ? "LINK · " + (Provider == QueryMode.Claude ? "CLAUDE" : "OLLAMA") + " · " + (ModelName ?? "").ToUpperInvariant() : "LINK REQUIRED";
            linkDot.Fill = ready ? Online : Amber;
            if (!ready) { Say(Provider + " 연결 필요 · 오른쪽 위 ⚙ 연결 설정을 먼저 저장하세요.", true); return; }
            Say(Provider == QueryMode.Claude ? "Claude · " + service.Options.ClaudeModel + " 대기 중" : "Ollama · " + service.Options.LocalModel + " · 이 PC 안에서 처리", false);
        }

        private void Say(string text, bool warning)
        {
            status.Text = text;
            status.Foreground = warning ? Amber : Muted;
            status.ToolTip = text;
        }

        private static CheckBox Scope(string caption, string title, bool on)
        {
            var box = new CheckBox { Content = caption, IsChecked = on, Foreground = Muted, FontSize = 12, Margin = new Thickness(0, 0, 5, 0),
                Template = Pill, Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center };
            box.ToolTip = title + "을 질문과 함께 보내기";
            AutomationProperties.SetName(box, title + " 포함");
            return box;
        }

        private static TextBox Multiline(string name, double height)
        {
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Solid(160, 4, 12, 20), Foreground = Bright,
                CaretBrush = Cyan, BorderBrush = Edge, BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 6),
                FontSize = 13, MinHeight = height, MaxHeight = Math.Max(height, 220), VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                SelectionBrush = Cyan };
            AutomationProperties.SetName(box, name);
            return box;
        }

        // A faint placeholder over an empty text box.
        private static FrameworkElement WithHint(TextBox box, string text)
        {
            var grid = new Grid();
            var placeholder = Ui.Text(text, box.FontSize, Solid(255, 90, 125, 145));
            placeholder.IsHitTestVisible = false; placeholder.VerticalAlignment = VerticalAlignment.Top;
            placeholder.Margin = new Thickness(box.Padding.Left + 3, box.Padding.Top + 1, 0, 0);
            grid.Children.Add(placeholder); grid.Children.Add(box);
            Panel.SetZIndex(placeholder, 1);
            box.TextChanged += delegate { placeholder.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            return grid;
        }

        private AssistantScope Scopes
        {
            get
            {
                var scope = AssistantScope.None;
                if (thisWeek.IsChecked == true) scope |= AssistantScope.ThisWeek;
                if (nextWeek.IsChecked == true) scope |= AssistantScope.NextWeek;
                if (openTasks.IsChecked == true) scope |= AssistantScope.OpenTasks;
                return scope;
            }
        }

        private void Reset()
        {
            if (active != null) { active.Cancel(); active = null; }
            history.Clear(); ClosePreview();
            transcript.Children.Clear(); transcript.Children.Add(empty);
            send.Visibility = Visibility.Visible; stop.Visibility = Visibility.Collapsed;
            SetPrompt(); Telemetry(); question.Focus();
        }

        internal void Prepare(string draft)
        {
            if (!String.IsNullOrWhiteSpace(question.Text)) question.AppendText("\n\n");
            question.AppendText(draft);
            question.CaretIndex = question.Text.Length;
            question.Focus();
        }

        internal void Submit(QueryMode mode, string prompt)
        {
            if (active != null) { Say("앞의 답변을 기다리는 중이에요. 중단하거나 답변 뒤에 보내세요.", true); return; }
            if (mode != Provider) provider.Selected = mode == QueryMode.Ollama ? 1 : 0;
            question.Text = prompt ?? "";
            var review = Review;
            if (review ? String.IsNullOrWhiteSpace(document.Text) : String.IsNullOrWhiteSpace(prompt))
            { Say(review ? "검토할 문서 내용을 붙여 넣으세요." : "질문을 입력하세요.", true); return; }
            if (!service.Ready(mode)) { Say(mode + " 연결 필요 · 오른쪽 위 ⚙ 연결 설정을 저장한 뒤 다시 보내세요.", true); return; }
            var request = review ? AssistantContext.ReviewRequest(document.Text, prompt) : prompt.Trim();
            var context = AssistantContext.Build(service.Planner, DateTime.Today, review ? AssistantScope.None : Scopes,
                service.Calendars == null ? null : service.Calendars.Events);
            var turn = new ChatTurn { Role = "user", Text = AssistantContext.Compose(request, context),
                Display = review ? "문서 검토 요청" + (String.IsNullOrWhiteSpace(prompt) ? "" : " · " + prompt.Trim()) + "\n(문서 " + document.Text.Trim().Length.ToString("N0") + "자)" : prompt.Trim() };
            if (history.Sum(t => t.Text.Length) + turn.Text.Length > AssistantContext.MaxConversation)
            { Say("대화가 너무 길어졌어요. 오른쪽 위 + 새 대화로 다시 시작하세요.", true); return; }
            if (mode == QueryMode.Claude && !service.Options.SendWithoutPreview) { ShowPreview(turn); return; }
            Send(mode, turn);
        }

        private void ShowPreview(ChatTurn turn)
        {
            pending = turn;
            var earlier = history.Count;
            previewTitle.Text = "OUTBOUND · CLAUDE · " + turn.Text.Length.ToString("N0") + "자" + (earlier > 0 ? " + 앞선 대화 " + earlier + "건" : "");
            preview.Text = turn.Text;
            previewPanel.Visibility = Visibility.Visible;
            composer.Visibility = Visibility.Collapsed;
            Say("보낼 내용을 확인하세요.", false);
            sendPreview.Focus();
        }

        private void ClosePreview()
        {
            pending = null; previewPanel.Visibility = Visibility.Collapsed; preview.Clear();
            composer.Visibility = Visibility.Visible;
        }

        private void Confirm()
        {
            var turn = pending;
            if (skipPreview.IsChecked == true)
            {
                var next = service.Options.Copy(); next.SendWithoutPreview = true;
                try { service.Save(next); } catch (PlannerInputException) { }
            }
            ClosePreview();
            if (turn != null) Send(QueryMode.Claude, turn);
        }

        private async void Send(QueryMode mode, ChatTurn turn)
        {
            if (transcript.Children.Contains(empty)) transcript.Children.Remove(empty);
            history.Add(turn);
            var bubble = Sent(turn);
            transcript.Children.Add(bubble);
            Arrive(bubble);
            question.Clear(); if (Review) document.Clear();
            var token = new CancellationTokenSource(); active = token;
            var waiting = Thinking(mode);
            transcript.Children.Add(waiting);
            Say(mode + " 처리 중…", false);
            linkState.Text = "PROCESSING";
            stop.Visibility = Visibility.Visible; send.Visibility = Visibility.Collapsed;
            Telemetry();
            scroller.ScrollToEnd();
            var watch = Stopwatch.StartNew();
            try
            {
                var reply = await service.Chat(mode, AssistantContext.SystemPrompt(DateTime.Now), history.ToArray(), Review, token.Token);
                if (active != token) return;
                history.Add(new ChatTurn { Role = "assistant", Text = reply.Text, Display = reply.Text });
                var answer = AssistantContext.Read(reply.Text);
                transcript.Children.Remove(waiting);
                var shown = Answer(answer, reply.Truncated, watch.Elapsed);
                transcript.Children.Add(shown);
                Arrive(shown);
                Say((mode == QueryMode.Claude ? "Claude · " + service.Options.ClaudeModel : "Ollama · " + service.Options.LocalModel) +
                    " · " + watch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초" +
                    (answer.Drafts.Length > 0 ? " · 등록할 초안 " + answer.Drafts.Length + "건" : ""), false);
            }
            catch (Exception e)
            {
                if (active != token) return;
                transcript.Children.Remove(waiting);
                history.Remove(turn); transcript.Children.Remove(bubble);
                if (transcript.Children.Count == 0) transcript.Children.Add(empty);
                question.Text = Review ? question.Text : turn.Display;
                Say(e is OperationCanceledException ? (token.IsCancellationRequested ? "요청을 중단했어요." : "응답 시간이 초과됐어요. 다시 보내세요.") :
                    e is PlannerInputException ? e.Message : mode == QueryMode.Ollama ? "Ollama 서버와 모델 상태를 확인하세요." : "Claude 서비스 연결을 확인하세요.", true);
            }
            finally
            {
                if (active == token) { active = null; stop.Visibility = Visibility.Collapsed; send.Visibility = Visibility.Visible; SetPromptLink(); }
                token.Dispose();
                Telemetry();
                scroller.ScrollToEnd();
            }
        }

        private void SetPromptLink()
        {
            var ready = service.Ready(Provider);
            linkState.Text = ready ? "LINK · " + (Provider == QueryMode.Claude ? "CLAUDE" : "OLLAMA") + " · " + (ModelName ?? "").ToUpperInvariant() : "LINK REQUIRED";
        }

        private FrameworkElement Thinking(QueryMode mode)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 12) };
            row.Children.Add(Core(26, false));
            var text = new TextBlock { FontFamily = Mono, FontSize = 12, Foreground = Cyan, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Text = "ANALYZING · " + (mode == QueryMode.Claude ? "CLAUDE" : "OLLAMA") + (Review ? " · 문서 검토" : " · 달력 맥락 연결") };
            Pulse(text, 1.4);
            row.Children.Add(text);
            AutomationProperties.SetName(row, "답변 기다리는 중");
            return row;
        }

        private static TextBox Selectable(string text, string name)
        {
            var box = new TextBox { Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, Background = Brushes.Transparent,
                Foreground = Bright, BorderThickness = new Thickness(0), FontSize = 13.5, Padding = new Thickness(0), SelectionBrush = Cyan };
            AutomationProperties.SetName(box, name);
            return box;
        }

        private static TextBlock Stamp(string text, Brush color)
        {
            return new TextBlock { Text = text, FontFamily = Mono, FontSize = 11, Foreground = color, Margin = new Thickness(0, 0, 0, 4) };
        }

        // The person's message on the right, with what actually went out (question plus calendar context) one click away.
        private FrameworkElement Sent(ChatTurn turn)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(70, 10, 0, 6) };
            var tag = Stamp("YOU · " + DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), CyanSoft);
            tag.HorizontalAlignment = HorizontalAlignment.Right;
            stack.Children.Add(tag);
            stack.Children.Add(new Border { Child = Selectable(turn.Display, "보낸 질문"), Background = CyanWash, BorderBrush = CyanSoft,
                BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 9), HorizontalAlignment = HorizontalAlignment.Right });
            if (turn.Text != turn.Display)
            {
                var detail = Selectable(turn.Text, "보낸 내용");
                detail.Foreground = Muted; detail.FontSize = 12; detail.FontFamily = Mono;
                var frame = new Border { Child = detail, BorderBrush = Edge, BorderThickness = new Thickness(1), Background = Solid(150, 4, 12, 20),
                    Padding = new Thickness(10, 6, 10, 7), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
                var toggle = Ui.Button("보낸 내용 보기", null, null, CyanSoft);
                toggle.FontSize = 11; toggle.Padding = new Thickness(4, 1, 4, 2); toggle.HorizontalAlignment = HorizontalAlignment.Right;
                toggle.Click += delegate
                {
                    var open = frame.Visibility != Visibility.Visible;
                    frame.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                    toggle.Content = open ? "보낸 내용 접기" : "보낸 내용 보기";
                };
                stack.Children.Add(toggle);
                stack.Children.Add(frame);
            }
            return stack;
        }

        private FrameworkElement Answer(AssistantAnswer answer, bool truncated, TimeSpan took)
        {
            var stack = new StackPanel();
            stack.Children.Add(Stamp("CORE · " + (ModelName ?? "").ToUpperInvariant() + " · " + took.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s", Cyan));
            var body = Selectable(answer.Text.Length == 0 ? "(등록 초안만 보냈어요)" : answer.Text, "AI 답변");
            body.FontSize = 14;
            stack.Children.Add(body);
            var tools = new WrapPanel { Margin = new Thickness(-4, 6, 0, 0) };
            var copy = Ui.Button("복사", delegate
            {
                try { Clipboard.SetText(answer.Text); Say("답변을 복사했어요.", false); }
                catch (System.Runtime.InteropServices.ExternalException) { Say("클립보드를 쓸 수 없어요.", true); }
            }, null, CyanSoft);
            copy.FontSize = 11; copy.Padding = new Thickness(4, 1, 4, 2);
            tools.Children.Add(copy);
            if (truncated) tools.Children.Add(Ui.Text("· 답변이 길어 중간에 끊겼어요. \"이어서\"라고 보내세요.", 11, Amber));
            if (answer.Problem != null) tools.Children.Add(Ui.Text("· " + answer.Problem, 11, Amber));
            stack.Children.Add(tools);

            if (answer.Drafts.Length > 0)
            {
                var cards = new StackPanel();
                var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var buttons = new List<Button>();
                var all = Ui.Button("모두 등록", null, Cyan, Deep);
                all.FontSize = 12; all.Padding = new Thickness(10, 3, 10, 4);
                if (answer.Drafts.Length > 1) { DockPanel.SetDock(all, Dock.Right); top.Children.Add(all); }
                top.Children.Add(new TextBlock { Text = "CALENDAR DRAFTS · " + answer.Drafts.Length, FontFamily = Mono, FontSize = 11, Foreground = Cyan,
                    VerticalAlignment = VerticalAlignment.Center });
                cards.Children.Add(top);
                foreach (var draft in answer.Drafts)
                {
                    var item = draft;
                    var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var add = Ui.Button("등록", null, GlassHigh, Bright);
                    add.FontSize = 12; add.Padding = new Thickness(10, 3, 10, 4);
                    AutomationProperties.SetName(add, "초안 등록 " + item.Title);
                    add.Click += delegate { Register(item, add); };
                    buttons.Add(add);
                    DockPanel.SetDock(add, Dock.Right); row.Children.Add(add);
                    var isTask = item.Kind == DraftKind.Task;
                    var kind = new Border { Child = Ui.Text(isTask ? "할 일" : "일정", 11, isTask ? Amber : Cyan, true),
                        BorderBrush = isTask ? Amber : Cyan, BorderThickness = new Thickness(1),
                        Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(kind, Dock.Left); row.Children.Add(kind);
                    var label = Ui.Text(item.Label, 12.5, Bright); label.TextWrapping = TextWrapping.Wrap;
                    row.Children.Add(label);
                    cards.Children.Add(row);
                }
                all.Click += delegate
                {
                    for (var i = 0; i < answer.Drafts.Length; i++) if (!answer.Drafts[i].Registered) Register(answer.Drafts[i], buttons[i]);
                    all.IsEnabled = false;
                };
                var panel = Hud(cards, new Thickness(12, 9, 10, 9), Solid(170, 6, 18, 28), false);
                panel.Margin = new Thickness(0, 10, 0, 0);
                stack.Children.Add(panel);
            }

            // A lit rail on the left marks the assistant's side of the conversation.
            var rail = new Border { Width = 2, Background = Cyan, Margin = new Thickness(0, 2, 12, 2), Effect = Glow(0.7) };
            var dock = new DockPanel { Margin = new Thickness(0, 8, 30, 12) };
            DockPanel.SetDock(rail, Dock.Left); dock.Children.Add(rail);
            dock.Children.Add(stack);
            return dock;
        }

        private void Register(AssistantDraft draft, Button button)
        {
            try
            {
                AssistantContext.Register(service.Planner, draft);
                button.Content = "등록됨"; button.IsEnabled = false;
                Say("'" + draft.Title + "'을 달력에 등록했어요.", false);
            }
            catch (PlannerInputException e) { Say(e.Message, true); }
        }
    }
}
