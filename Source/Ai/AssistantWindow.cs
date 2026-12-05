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

namespace CtrlDesk
{
    internal sealed class AiAnswerWindow : Window
    {
        private static readonly Brush Deep = Ui.Surface, Glass = Ui.Raised, GlassHigh = Ui.Raised, Edge = Ui.Line;
        private static readonly Brush Cyan = Ui.Accent, CyanSoft = Ui.Dim, CyanWash = Ui.CalendarSelected;
        private static readonly Brush Bright = Ui.Ink, Muted = Ui.Dim, Amber = Ui.Warning;

        private readonly AiAssistant service;
        private List<ChatTurn> history = new List<ChatTurn>();
        private sealed class Conversation
        {
            internal List<ChatTurn> Turns;
            internal UIElement[] Messages;
            internal string Draft, Document;
        }
        private readonly Dictionary<QueryMode,Conversation> conversations = new Dictionary<QueryMode,Conversation>();
        private QueryMode currentProvider;
        private readonly StackPanel transcript = new StackPanel();
        private readonly ScrollViewer scroller;
        private readonly TextBox question, document, preview;
        private readonly TextBlock status, previewTitle, hint, emptyNote, scopeSummary, linkState;

        private readonly Button send, stop, sendPreview;
        private readonly ChoiceStrip task, provider;
        private readonly CheckBox thisWeek, nextWeek, openTasks, skipPreview;
        private readonly FrameworkElement documentField, composer, suggestions;
        private readonly Border composerFrame;
        private readonly FrameworkElement previewPanel;
        private readonly FrameworkElement empty;

        private CancellationTokenSource active;
        private ChatTurn pending;
        private string previewModel, preparedMeetingId;

        private static readonly ControlTemplate Pill = (ControlTemplate)XamlReader.Parse(
            @"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>
              <Border x:Name='B' CornerRadius='2' Background='Transparent' BorderBrush='#404D4E' BorderThickness='1' Padding='8,2,10,3'>
                <StackPanel Orientation='Horizontal'>
                  <TextBlock x:Name='M' Text='&#xE710;' FontFamily='Segoe MDL2 Assets' FontSize='9' Margin='0,1,6,0' VerticalAlignment='Center'/>
                  <ContentPresenter VerticalAlignment='Center'/></StackPanel></Border>
              <ControlTemplate.Triggers>
                <Trigger Property='IsChecked' Value='True'><Setter TargetName='B' Property='Background' Value='#304944'/>
                  <Setter TargetName='B' Property='BorderBrush' Value='#97E8D1'/><Setter TargetName='M' Property='Text' Value='&#xE73E;'/>
                  <Setter Property='Foreground' Value='#EFF6FE'/></Trigger>
                <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='#97E8D1'/></Trigger>
                <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='B' Property='BorderBrush' Value='White'/></Trigger>
                <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
              </ControlTemplate.Triggers></ControlTemplate>");

        internal AiAnswerWindow(AiAssistant service, QueryMode mode)
        {
            this.service = service;
            Title = "CtrlDesk · AI 비서";
            var work = SystemParameters.WorkArea;
            Width = Math.Min(700, work.Width);
            Height = Math.Min(800, work.Height);
            MinWidth = Math.Min(460, Width);
            MinHeight = Math.Min(460, Height);
            Background = Deep;
            FontFamily = Ui.Typeface;
            Foreground = Bright;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var root = new Grid { Background = Ui.Surface };
            var layout = new DockPanel();
            root.Children.Add(layout);
            var bar = new DockPanel { Margin = new Thickness(16, 10, 14, 10) };
            var setup = Ui.IconButton("", "연결 설정", delegate { service.OpenSettings(Provider); });
            var fresh = Ui.Button("새 대화", delegate { Reset(); }, Ui.Raised, Ui.Ink);
            fresh.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(setup, Dock.Right);
            bar.Children.Add(setup);
            DockPanel.SetDock(fresh, Dock.Right);
            bar.Children.Add(fresh);
            linkState = Ui.Text("", 13, Ui.Dim);
            linkState.VerticalAlignment = VerticalAlignment.Center;
            linkState.TextTrimming = TextTrimming.CharacterEllipsis;
            bar.Children.Add(linkState);
            DockPanel.SetDock(bar, Dock.Top);
            layout.Children.Add(bar);

            var strip = new DockPanel { Margin = new Thickness(14, 0, 14, 0) };
            var pickers = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var initialProvider = Math.Max(0, Array.IndexOf(AiProviders.Choices, mode));
            currentProvider = AiProviders.Choices[initialProvider];
            provider = new ChoiceStrip(initialProvider, AiProviders.Choices.Select(choice => choice.ToString()).ToArray());
            provider.Margin = new Thickness(0, 6, 8, 6);
            task = new ChoiceStrip(0, "대화", "문서 검토");
            task.Margin = new Thickness(0, 6, 0, 6);
            pickers.Children.Add(provider);
            pickers.Children.Add(task);
            DockPanel.SetDock(pickers, Dock.Left);
            strip.Children.Add(pickers);
            scopeSummary = new TextBlock { FontFamily = Ui.Typeface, FontSize = 11, Foreground = CyanSoft, HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 0, 0) };
            strip.Children.Add(scopeSummary);
            var stripFrame = new Border { Child = strip, BorderBrush = Edge, BorderThickness = new Thickness(0, 1, 0, 1), Background = Deep };
            DockPanel.SetDock(stripFrame, Dock.Top);
            layout.Children.Add(stripFrame);

            // Bottom: the first-send preview or the composer, then one status line.
            var bottom = new StackPanel { Margin = new Thickness(16, 8, 16, 12) };

            var previewBody = new StackPanel();
            previewTitle = new TextBlock { FontFamily = Ui.Typeface, FontSize = 12, Foreground = Cyan, TextWrapping = TextWrapping.Wrap };
            previewBody.Children.Add(previewTitle);
            var previewNote = Ui.Text("질문과 선택한 자료를 확인하세요. 이전 대화가 있으면 같은 서비스에 함께 보냅니다.", 12, Muted);
            previewNote.TextWrapping = TextWrapping.Wrap;
            previewNote.Margin = new Thickness(0, 4, 0, 0);
            previewBody.Children.Add(previewNote);
            preview = Multiline("전송 미리보기", 90);
            preview.IsReadOnly = true;
            preview.MaxHeight = 170;
            preview.Margin = new Thickness(0, 8, 0, 0);
            preview.FontFamily = Ui.Typeface;
            preview.FontSize = 12;
            preview.Foreground = Muted;
            previewBody.Children.Add(preview);
            var previewActions = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            sendPreview = Ui.Button("전송", delegate { Confirm(); }, Cyan, Deep);
            sendPreview.FontWeight = FontWeights.SemiBold;
            sendPreview.Padding = new Thickness(16, 5, 16, 6);
            AutomationProperties.SetName(sendPreview, "미리보기 확인 후 보내기");
            var cancel = Ui.Button("취소", delegate { ClosePreview(); Say("보내지 않았어요. 질문은 그대로 남겨 뒀어요.", true); }, null, Muted);
            cancel.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(cancel, Dock.Right);
            previewActions.Children.Add(cancel);
            DockPanel.SetDock(sendPreview, Dock.Right);
            previewActions.Children.Add(sendPreview);
            skipPreview = new CheckBox { Content = "이 서비스에 일반 질문 바로 보내기", IsChecked = false, Foreground = Muted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            skipPreview.ToolTip = "AI 연결 설정에서 다시 켤 수 있어요. 보낸 메시지마다 [보낸 내용]으로 확인할 수 있어요.";
            previewActions.Children.Add(skipPreview);
            previewBody.Children.Add(previewActions);
            previewPanel = PanelFrame(previewBody, new Thickness(16, 12, 16, 12), GlassHigh, true);
            previewPanel.Visibility = Visibility.Collapsed;
            bottom.Children.Add(previewPanel);

            var box = new StackPanel();
            document = Multiline("현지 팀 문서 내용", 110);
            document.Background = Deep;
            document.MaxHeight = 200;
            documentField = WithHint(document, "검토할 문서 내용을 여기에 붙여 넣으세요 · 텍스트, 엑셀 표 그대로");
            documentField.Visibility = Visibility.Collapsed;
            documentField.Margin = new Thickness(0, 0, 0, 8);
            box.Children.Add(documentField);
            var line = new DockPanel();
            var prompt = new TextBlock { Text = "›", FontFamily = Ui.Typeface, FontSize = 20, Foreground = Cyan, Margin = new Thickness(0, -3, 8, 0),
                VerticalAlignment = VerticalAlignment.Top };
            DockPanel.SetDock(prompt, Dock.Left);
            line.Children.Add(prompt);
            question = Multiline("AI에 보낼 질문", 44);
            question.Background = Brushes.Transparent;
            question.BorderThickness = new Thickness(0);
            question.Padding = new Thickness(0, 2, 2, 4);
            question.FontSize = 14.5;
            question.MaxHeight = 180;
            question.MaxLength = 12000;
            question.PreviewKeyDown += delegate(object o, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; Submit(Provider, question.Text); }
            };
            var questionField = WithHint(question, "질문을 입력하세요");
            hint = (TextBlock)((Grid)questionField).Children[0];
            line.Children.Add(questionField);
            box.Children.Add(line);
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            send = Ui.Button("", delegate { Submit(Provider, question.Text); }, Cyan, Deep);
            send.Content = Ui.Icon("", 14, Deep);
            send.Width = 40;
            send.Height = 32;
            send.Padding = new Thickness(0);
            send.ToolTip = "보내기 (Enter)";
            AutomationProperties.SetName(send, "보내기");
            stop = Ui.Button("", delegate { if (active != null) active.Cancel(); }, GlassHigh);
            stop.Content = Ui.Icon("", 12, Amber);
            stop.Width = 40;
            stop.Height = 32;
            stop.Padding = new Thickness(0);
            stop.ToolTip = "중단";
            AutomationProperties.SetName(stop, "중단");
            stop.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(send, Dock.Right);
            row.Children.Add(send);
            DockPanel.SetDock(stop, Dock.Right);
            row.Children.Add(stop);
            var scopes = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var scopeLabel = new TextBlock { Text = "함께 보낼 내용", FontFamily = Ui.Typeface, FontSize = 11, Foreground = CyanSoft, Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center, ToolTip = "질문과 함께 보낼 달력 범위" };
            thisWeek = Scope("이번 주", "이번 주 일정", false);
            nextWeek = Scope("다음 주", "다음 주 일정", false);
            openTasks = Scope("할 일", "미완료 할 일", false);
            scopes.Children.Add(scopeLabel);
            scopes.Children.Add(thisWeek);
            scopes.Children.Add(nextWeek);
            scopes.Children.Add(openTasks);
            row.Children.Add(scopes);
            box.Children.Add(row);
            composer = PanelFrame(box, new Thickness(14, 12, 12, 10), Glass, false);
            composerFrame = (Border)composer;
            question.GotKeyboardFocus += delegate { composerFrame.BorderBrush = Cyan; };
            question.LostKeyboardFocus += delegate { composerFrame.BorderBrush = Edge; };
            bottom.Children.Add(composer);

            var foot = new DockPanel { Margin = new Thickness(2, 7, 2, 0) };
            var keys = new TextBlock { Text = "Enter 전송 · Shift+Enter 줄바꿈", FontFamily = Ui.Typeface, FontSize = 11, Foreground = CyanSoft };
            DockPanel.SetDock(keys, Dock.Right);
            foot.Children.Add(keys);
            status = new TextBlock { FontSize = 11, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Ui.Typeface };
            AutomationProperties.SetName(status, "AI 상태");
            foot.Children.Add(status);
            bottom.Children.Add(foot);
            DockPanel.SetDock(bottom, Dock.Bottom);
            layout.Children.Add(bottom);

            var welcome = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 470, Margin = new Thickness(0, 34, 0, 20) };

            var hello = Ui.Text("무엇을 확인할까요?", 20, Bright, true);
            hello.HorizontalAlignment = HorizontalAlignment.Center;
            hello.Margin = new Thickness(0, 0, 0, 6);
            welcome.Children.Add(hello);
            emptyNote = Ui.Text("", 12, Muted);
            emptyNote.TextWrapping = TextWrapping.Wrap;
            emptyNote.TextAlignment = TextAlignment.Center;
            emptyNote.Margin = new Thickness(0, 0, 0, 16);
            welcome.Children.Add(emptyNote);
            var starters = new StackPanel();
            var samples = new[] { "다음 주 일정을 현장별로 정리해줘", "이번 주 할 일 우선순위 정해줘", "아래 메일 내용으로 미팅 잡아줘:\n" };
            for (var i = 0; i < samples.Length; i++)
            {
                var text = samples[i];
                var preset = i;
                var caption = text.Split('\n')[0].TrimEnd(':');
                var label = new DockPanel();
                var arrow = Ui.Icon("", 10, CyanSoft);
                DockPanel.SetDock(arrow, Dock.Right);
                label.Children.Add(arrow);
                label.Children.Add(Ui.Text(caption, 13, Bright));
                var starter = Ui.Button("", delegate {
                    if (preset == 0) nextWeek.IsChecked = true;
                    if (preset == 1) openTasks.IsChecked = true;
                    question.Text = text; question.Focus(); question.CaretIndex = question.Text.Length;
                }, null);
                starter.Content = label;
                starter.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                starter.Padding = new Thickness(14, 10, 12, 11);
                AutomationProperties.SetName(starter, caption);
                var card = PanelFrame(starter, new Thickness(0), Glass, false);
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

            task.Changed += delegate { ClosePreview(); SetMode(); SetPrompt(); UpdateScopeLabel(); };
            provider.Changed += delegate { SwitchProvider(); };
            service.ModeChanged += OnServiceMode;
            if (service.Calendars != null) service.Calendars.DisclosureChanged += OnDisclosureChanged;
            SetMode();
            SetPrompt();
            RoutedEventHandler scopeChanged = delegate { UpdateScopeLabel(); };
            foreach (var option in new[] { thisWeek, nextWeek, openTasks })
            {
                option.Checked += scopeChanged;
                option.Unchecked += scopeChanged;
            }
            UpdateScopeLabel();
            Loaded += delegate { question.Focus(); };
            Closed += delegate { if (service.Calendars != null) service.Calendars.DisclosureChanged -= OnDisclosureChanged; service.ModeChanged -= OnServiceMode; if (active != null) { active.Cancel(); active = null; } };
        }

        private QueryMode Provider { get { return AiProviders.Choices[provider.Selected]; } }
        private bool Review { get { return task.Selected == 1; } }
        private string ModelName { get { return service.Options.Model(Provider); } }

        private void OnDisclosureChanged()
        {
            bool affected = history.Any(t => t.IncludesSubscriptions);
            bool draftChanged = preparedMeetingId != null && !SubscriptionPolicy.SharesDetails(PreparedMeeting());
            if (draftChanged) preparedMeetingId = null;
            foreach (var conversation in conversations.Values)
                if (conversation.Turns.Any(t => t.IncludesSubscriptions)) conversation.Turns.Clear();
            if (affected)
            {
                if (active != null) active.Cancel();
                history.Clear();
            }
            if ((pending != null && pending.IncludesSubscriptions) || (affected && pending != null))
            { ClosePreview(); affected = true; }
            if (affected || draftChanged)
            {
                UpdateScopeLabel();
                Say("달력 공유 범위가 바뀌었습니다. 현재 설정으로 다시 보내기를 누르세요.", true);
            }
        }

        private void OnServiceMode(object sender,EventArgs e)
        {
            var index=Array.IndexOf(AiProviders.Choices,service.Mode);
            if(active==null && index>=0 && index!=provider.Selected)provider.Selected=index;
            else if(active==null)SetPrompt();
        }
        private void SwitchProvider()
        {
            if(Provider==currentProvider)return;
            ClosePreview();
            preparedMeetingId = null;
            conversations[currentProvider]=new Conversation {Turns=history,Messages=transcript.Children.Cast<UIElement>().Where(x=>x!=empty).ToArray(),
                Draft=question.Text,Document=document.Text};
            Conversation prior;
            conversations.TryGetValue(Provider,out prior);
            currentProvider=Provider;
            transcript.Children.Clear();
            history=prior==null?new List<ChatTurn>():prior.Turns;
            if(prior!=null)foreach(var item in prior.Messages)transcript.Children.Add(item);
            if(transcript.Children.Count==0)transcript.Children.Add(empty);
            question.Text=prior==null?"":prior.Draft;
            document.Text=prior==null?"":prior.Document;
            thisWeek.IsChecked=nextWeek.IsChecked=openTasks.IsChecked=false;
            service.Select(Provider);
            SetPrompt();
            UpdateScopeLabel();
            scroller.ScrollToEnd();
        }

        private static Border PanelFrame(UIElement child, Thickness padding, Brush fill, bool highlight)
        {
            return new Border { Child = child, Background = fill, BorderBrush = highlight ? Ui.Accent : Ui.Line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = padding };
        }

        private void UpdateScopeLabel()
        {
            var scopes = new List<string>();
            if (!Review)
            {
                if (preparedMeetingId != null) scopes.Add("선택한 회의");
                if (thisWeek.IsChecked == true) scopes.Add("이번 주");
                if (nextWeek.IsChecked == true) scopes.Add("다음 주");
                if (openTasks.IsChecked == true) scopes.Add("할 일");
            }
            else scopes.Add("문서");
            if (history.Count > 0) scopes.Add("이전 대화 " + history.Count + "건");
            scopeSummary.Text = scopes.Count == 0 ? "질문만 전송" : String.Join(" · ", scopes);
            scopeSummary.ToolTip = scopeSummary.Text;
        }

        private void SetMode()
        {
            documentField.Visibility = Review ? Visibility.Visible : Visibility.Collapsed;
            suggestions.Visibility = Review ? Visibility.Collapsed : Visibility.Visible;
            thisWeek.IsEnabled = nextWeek.IsEnabled = openTasks.IsEnabled = !Review;
            hint.Text = Review ? "확인하고 싶은 점이 있으면 적어 주세요 (선택)" : "질문을 입력하세요";
            emptyNote.Text = Review
                ? "현지 팀 문서를 붙여 넣으면 체크 포인트와 질문 목록으로 정리해요. 검토할 부분을 직접 선택해 주세요."
                : "질문만 보내거나 아래에서 함께 보낼 일정을 선택하세요. 제안된 일정은 등록 버튼으로 저장합니다.";
        }

        private void SetPrompt()
        {
            if (active != null) return;
            var ready = service.Ready(Provider);
            linkState.Text = ready ? Provider + " · " + ModelName : Provider + " 연결 필요";
            if (!ready) { Say(Provider + " 연결 필요 · 오른쪽 위 ⚙ 연결 설정을 먼저 저장하세요.", true); return; }
            Say(AiProviders.Destination(Provider)+" · "+ModelName,false);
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
            var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Background = Deep, Foreground = Bright,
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
            var placeholder = Ui.Text(text, box.FontSize, Ui.Dim);
            placeholder.IsHitTestVisible = false;
            placeholder.VerticalAlignment = VerticalAlignment.Top;
            placeholder.Margin = new Thickness(box.Padding.Left + 3, box.Padding.Top + 1, 0, 0);
            grid.Children.Add(placeholder);
            grid.Children.Add(box);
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
            preparedMeetingId = null;
            provider.IsEnabled=task.IsEnabled=true;
            history.Clear();
            ClosePreview();
            transcript.Children.Clear();
            transcript.Children.Add(empty);
            send.Visibility = Visibility.Visible;
            stop.Visibility = Visibility.Collapsed;
            SetPrompt();
            UpdateScopeLabel();
            question.Focus();
        }

        private CalendarEntry PreparedMeeting()
        {
            return service.Calendars == null || preparedMeetingId == null ? null :
                service.Calendars.Events.FirstOrDefault(e => e.Id == preparedMeetingId);
        }

        internal void Prepare(string draft, string meetingId = null)
        {
            ClosePreview();
            task.Selected = 0;
            preparedMeetingId = meetingId;
            UpdateScopeLabel();
            if (!String.IsNullOrWhiteSpace(question.Text)) question.AppendText("\n\n");
            question.AppendText(draft);
            question.CaretIndex = question.Text.Length;
            question.Focus();
        }

        internal void Submit(QueryMode mode, string prompt)
        {
            if (active != null) { Say("앞의 답변을 기다리는 중이에요. 중단하거나 답변 뒤에 보내세요.", true); return; }
            if (mode != Provider) provider.Selected = Array.IndexOf(AiProviders.Choices,mode);
            question.Text = prompt ?? "";
            var review = Review;
            if (review ? String.IsNullOrWhiteSpace(document.Text) : String.IsNullOrWhiteSpace(prompt))
            { Say(review ? "검토할 문서 내용을 붙여 넣으세요." : "질문을 입력하세요.", true); return; }
            if (!service.Ready(mode)) { Say(mode + " 연결 필요 · 오른쪽 위 ⚙ 연결 설정을 저장한 뒤 다시 보내세요.", true); return; }
            var request = review ? AssistantContext.ReviewRequest(document.Text, prompt) : prompt.Trim();
            var context = AssistantContext.Build(service.Planner, DateTime.Today, review ? AssistantScope.None : Scopes,
                service.Calendars == null ? null : service.Calendars.Events);
            bool attachMeeting = !review && preparedMeetingId != null;
            if (attachMeeting)
            {
                var meeting = PreparedMeeting();
                if (!SubscriptionPolicy.SharesDetails(meeting))
                { preparedMeetingId = null; UpdateScopeLabel(); Say("회의 공유 범위가 바뀌었습니다. 보낼 내용을 다시 확인하세요.", true); return; }
                context = (context + "\n\n선택한 회의\n" + UnifiedSearch.Join(meeting.DateLabel, meeting.Title, meeting.Location)).Trim();
            }
            var turn = new ChatTurn { Role = "user", Text = AssistantContext.Compose(request, context),
                IncludesSubscriptions = attachMeeting || !review && service.Calendars != null && (Scopes & (AssistantScope.ThisWeek | AssistantScope.NextWeek)) != 0,
                Display = review ? "문서 검토 요청" + (String.IsNullOrWhiteSpace(prompt) ? "" : " · " + prompt.Trim()) + "\n(문서 " + document.Text.Trim().Length.ToString("N0") + "자)" : prompt.Trim() };
            if (history.Sum(t => t.Text.Length) + turn.Text.Length > AssistantContext.MaxConversation)
            { Say("대화가 너무 길어졌어요. 오른쪽 위 새 대화로 다시 시작하세요.", true); return; }
            if (!service.Options.SkipPreview(mode) || review || turn.IncludesSubscriptions || Scopes != AssistantScope.None || history.Any(t => t.Text != t.Display))
            {
                ShowPreview(turn);
                return;
            }
            Send(mode, turn);
        }

        private void ShowPreview(ChatTurn turn)
        {
            pending = turn;
            previewModel = ModelName;
            var earlier = history.Count;
            skipPreview.IsChecked=service.Options.SkipPreview(Provider);
            previewTitle.Text = AiProviders.Destination(Provider) + " · " + previewModel + " · " + turn.Text.Length.ToString("N0") + "자" + (earlier > 0 ? " + 앞선 대화 " + earlier + "건" : "");
            preview.Text = turn.Text;
            if(earlier>0)preview.AppendText("\n\n이 서비스의 이전 대화\n"+String.Join("\n\n",history.Select(t=>(t.Role=="user"?"나":"AI")+" · "+t.Text)));
            previewPanel.Visibility = Visibility.Visible;
            composer.Visibility = Visibility.Collapsed;
            Say("보낼 내용을 확인하세요.", false);
            sendPreview.Focus();
        }

        private void ClosePreview()
        {
            pending = null;
            previewModel = null;
            previewPanel.Visibility = Visibility.Collapsed;
            preview.Clear();
            composer.Visibility = Visibility.Visible;
        }

        private void Confirm()
        {
            var turn = pending;
            if (turn != null && !String.Equals(previewModel, ModelName, StringComparison.Ordinal))
            {
                ShowPreview(turn);
                Say("선택한 모델이 바뀌었어요. 새 수신 모델을 확인하세요.", true);
                return;
            }
            if (turn != null && (skipPreview.IsChecked==true)!=service.Options.SkipPreview(Provider))
            {
                var next = service.Options.Copy();
                next.SetSkipPreview(Provider,skipPreview.IsChecked==true);
                try { service.Save(next); } catch (PlannerInputException) { }
            }
            ClosePreview();
            if (turn != null) Send(Provider, turn);
        }

        private async void Send(QueryMode mode, ChatTurn turn)
        {
            if (transcript.Children.Contains(empty)) transcript.Children.Remove(empty);
            history.Add(turn);
            var bubble = Sent(turn);
            transcript.Children.Add(bubble);
            var submittedMeeting = preparedMeetingId;
            var submittedQuestion = question.Text;
            var submittedDocument = Review ? document.Text : null;
            var token = new CancellationTokenSource();
            active = token;
            provider.IsEnabled=task.IsEnabled=false;
            var waiting = Thinking(mode);
            transcript.Children.Add(waiting);
            Say(mode + " 처리 중…", false);
            linkState.Text = Provider + " 답변 작성 중";
            stop.Visibility = Visibility.Visible;
            send.Visibility = Visibility.Collapsed;
            UpdateScopeLabel();
            scroller.ScrollToEnd();
            var watch = Stopwatch.StartNew();
            try
            {
                var reply = await service.Chat(mode, AssistantContext.SystemPrompt(DateTime.Now), history.ToArray(), Review, token.Token);
                if (active != token) return;
                token.Token.ThrowIfCancellationRequested();
                if (question.Text == submittedQuestion)
                {
                    question.Clear();
                    if (!Review && preparedMeetingId == submittedMeeting) preparedMeetingId = null;
                }
                if (submittedDocument != null && document.Text == submittedDocument) document.Clear();
                history.Add(new ChatTurn { Role = "assistant", Text = reply.Text, Display = reply.Text });
                var answer = AssistantContext.Read(reply.Text);
                transcript.Children.Remove(waiting);
                var shown = Answer(answer, reply.Truncated, watch.Elapsed);
                transcript.Children.Add(shown);
                Say((mode+" · "+service.Options.Model(mode)) +
                    " · " + watch.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초" +
                    (answer.Drafts.Length > 0 ? " · 등록할 초안 " + answer.Drafts.Length + "건" : ""), false);
            }
            catch (Exception e)
            {
                if (active != token) return;
                transcript.Children.Remove(waiting);
                history.Remove(turn);
                transcript.Children.Remove(bubble);
                if (transcript.Children.Count == 0) transcript.Children.Add(empty);
                Say(e is OperationCanceledException ? (token.IsCancellationRequested ? "요청을 중단했어요." : "응답 시간이 초과됐어요. 다시 보내세요.") :
                    e is PlannerInputException ? e.Message : mode+" 서비스 연결을 확인하세요.", true);
            }
            finally
            {
                if (active == token) { active = null; provider.IsEnabled=task.IsEnabled=true; stop.Visibility = Visibility.Collapsed; send.Visibility = Visibility.Visible; SetPromptLink(); }
                token.Dispose();
                UpdateScopeLabel();
                scroller.ScrollToEnd();
            }
        }

        private void SetPromptLink()
        {
            var ready = service.Ready(Provider);
            linkState.Text = ready ? Provider + " · " + ModelName : Provider + " 연결 필요";
        }

        private FrameworkElement Thinking(QueryMode mode)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 12) };
            var text = new TextBlock { FontFamily = Ui.Typeface, FontSize = 12, Foreground = Cyan, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Text = mode+" 답변 작성 중" + (Review ? " · 문서 검토" : "") };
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
            return new TextBlock { Text = text, FontFamily = Ui.Typeface, FontSize = 11, Foreground = color, Margin = new Thickness(0, 0, 0, 4) };
        }

        // The person's message on the right, with what actually went out (question plus calendar context) one click away.
        private FrameworkElement Sent(ChatTurn turn)
        {
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(70, 10, 0, 6) };
            var tag = Stamp( "내 질문 · " + DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture), CyanSoft);
            tag.HorizontalAlignment = HorizontalAlignment.Right;
            stack.Children.Add(tag);
            stack.Children.Add(new Border { Child = Selectable(turn.Display, "보낸 질문"), Background = CyanWash, BorderBrush = CyanSoft,
                BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 9), HorizontalAlignment = HorizontalAlignment.Right });
            {
                var detail = Selectable(turn.Text, "보낸 내용");
                detail.Foreground = Muted;
                detail.FontSize = 12;
                detail.FontFamily = Ui.Typeface;
                var frame = new Border { Child = detail, BorderBrush = Edge, BorderThickness = new Thickness(1), Background = Deep,
                    Padding = new Thickness(10, 6, 10, 7), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
                var toggle = Ui.Button("보낸 내용 보기", null, null, CyanSoft);
                toggle.FontSize = 11;
                toggle.Padding = new Thickness(4, 1, 4, 2);
                toggle.HorizontalAlignment = HorizontalAlignment.Right;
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
            stack.Children.Add(Stamp(Provider + " · " + ModelName + " · " + took.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "초", Cyan));
            var body = Selectable(answer.Text.Length == 0 ? "(등록 초안만 보냈어요)" : answer.Text, "AI 답변");
            body.FontSize = 14;
            stack.Children.Add(body);
            var tools = new WrapPanel { Margin = new Thickness(-4, 6, 0, 0) };
            var copy = Ui.Button("복사", delegate
            {
                try { Clipboard.SetText(answer.Text); Say("답변을 복사했어요.", false); }
                catch (System.Runtime.InteropServices.ExternalException) { Say("클립보드를 쓸 수 없어요.", true); }
            }, null, CyanSoft);
            copy.FontSize = 11;
            copy.Padding = new Thickness(4, 1, 4, 2);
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
                all.FontSize = 12;
                all.Padding = new Thickness(10, 3, 10, 4);
                if (answer.Drafts.Length > 1) { DockPanel.SetDock(all, Dock.Right); top.Children.Add(all); }
                top.Children.Add(new TextBlock { Text = "등록할 초안  " + answer.Drafts.Length, FontFamily = Ui.Typeface, FontSize = 11, Foreground = Cyan,
                    VerticalAlignment = VerticalAlignment.Center });
                cards.Children.Add(top);
                foreach (var draft in answer.Drafts)
                {
                    var item = draft;
                    var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3) };
                    var add = Ui.Button("등록", null, GlassHigh, Bright);
                    add.FontSize = 12;
                    add.Padding = new Thickness(10, 3, 10, 4);
                    AutomationProperties.SetName(add, "초안 등록 " + item.Title);
                    add.Click += delegate { Register(item, add); };
                    buttons.Add(add);
                    DockPanel.SetDock(add, Dock.Right);
                    row.Children.Add(add);
                    var isTask = item.Kind == DraftKind.Task;
                    var kind = new Border { Child = Ui.Text(isTask ? "할 일" : "일정", 11, isTask ? Amber : Cyan, true),
                        BorderBrush = isTask ? Amber : Cyan, BorderThickness = new Thickness(1),
                        Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
                    DockPanel.SetDock(kind, Dock.Left);
                    row.Children.Add(kind);
                    var label = Ui.Text(item.Label, 12.5, Bright);
                    label.TextWrapping = TextWrapping.Wrap;
                    row.Children.Add(label);
                    cards.Children.Add(row);
                }
                all.Click += delegate
                {
                    for (var i = 0; i < answer.Drafts.Length; i++) if (!answer.Drafts[i].Registered) Register(answer.Drafts[i], buttons[i]);
                    all.IsEnabled = false;
                };
                var panel = PanelFrame(cards, new Thickness(12, 9, 10, 9), Glass, false);
                panel.Margin = new Thickness(0, 10, 0, 0);
                stack.Children.Add(panel);
            }

            var rail = new Border { Width = 2, Background = Cyan, Margin = new Thickness(0, 2, 12, 2) };
            var dock = new DockPanel { Margin = new Thickness(0, 8, 30, 12) };
            DockPanel.SetDock(rail, Dock.Left);
            dock.Children.Add(rail);
            dock.Children.Add(stack);
            return dock;
        }

        private void Register(AssistantDraft draft, Button button)
        {
            try
            {
                AssistantContext.Register(service.Planner, draft);
                button.Content = "등록됨";
                button.IsEnabled = false;
                Say("'" + draft.Title + "'을 달력에 등록했어요.", false);
            }
            catch (PlannerInputException e) { Say(e.Message, true); }
        }
    }
}
