using System;
using System.ComponentModel;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace WorkCalendar
{
    internal sealed class SearchWindow : Window, IDisposable
    {
        private readonly CloudLibrary cloud;
        private readonly PlannerStore planner;
        private readonly PlannerEditor editor;
        internal string ArchiveRoot;
        internal Action<UnifiedHit> OpenHit;
        internal Func<string, CalendarEntry[]> LocalEvents;
        private readonly DesktopPreferences preferences;
        private readonly DispatcherTimer searchTimer;
        private readonly TextBox query;
        private readonly TextBlock placeholder;
        private readonly TextBlock status;
        private readonly TextBlock empty;
        private readonly ListBox results;
        private readonly Dictionary<SearchSource, Button> filters = new Dictionary<SearchSource, Button>();
        private SearchSource filter = SearchSource.All;
        private CancellationTokenSource activeSearch;
        private string displayedQuery;
        private bool exiting;

        internal SearchWindow(CloudLibrary cloud, PlannerStore planner, PlannerEditor editor, DesktopPreferences preferences)
        {
            this.cloud = cloud;
            this.planner = planner;
            this.editor = editor;
            this.preferences = preferences;
            Title = "CtrlDesk 검색";
            Width = 544;
            Height = 502;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            FontFamily = Ui.Typeface;
            UseLayoutRounding = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);

            var panel = new Border
            {
                Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(18), Padding = new Thickness(20, 15, 20, 13)
            };
            var layout = new Grid();
            foreach (var height in new[] { 40, 47, 39, -1, 29 })
                layout.RowDefinitions.Add(new RowDefinition { Height = height < 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(height) });

            var header = new DockPanel { LastChildFill = true };
            var close = Ui.Button("×", delegate { Hide(); });
            close.Width = 32;
            close.Height = 30;
            close.Padding = new Thickness(0);
            close.FontSize = 20;
            AutomationProperties.SetName(close, "검색 창 닫기");
            close.ToolTip = "닫기  Esc";
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            var title = Ui.Text("검색", 20, Ui.Ink, true);
            title.MouseLeftButtonDown += delegate { if (Mouse.LeftButton == MouseButtonState.Pressed) DragMove(); };
            header.Children.Add(title);
            Place(layout, header, 0);

            var field = new Grid();
            placeholder = Ui.Text("설비코드 · 일정 · 할 일 · 보관 자료", 14, Ui.Dim);
            placeholder.IsHitTestVisible = false;
            placeholder.Margin = new Thickness(13, 0, 0, 1);
            query = new TextBox
            {
                FontFamily = Ui.Typeface, FontSize = 14, Foreground = Ui.Ink,
                CaretBrush = Ui.Accent, Background = Brushes.Transparent,
                BorderThickness = new Thickness(0), Padding = new Thickness(12, 0, 12, 0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(query, "일정·할 일 검색어");
            field.Children.Add(query);
            field.Children.Add(placeholder);
            Place(layout, new Border
            {
                Background = Ui.Raised, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9), Margin = new Thickness(0, 4, 0, 0), Child = field
            }, 1);

            var filterBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            foreach (var entry in new[]
            {
                new KeyValuePair<SearchSource,string>(SearchSource.All, "전체"),
                new KeyValuePair<SearchSource,string>(SearchSource.Calendar, "일정"),
                new KeyValuePair<SearchSource,string>(SearchSource.ToDo, "내 할 일"),
                new KeyValuePair<SearchSource,string>(SearchSource.Archive, "자료·회신")
            })
            {
                var kind = entry.Key;
                var button = Ui.Button(entry.Value, delegate { SetFilter(kind); });
                button.FontSize = 11;
                button.Height = 24;
                button.Margin = new Thickness(0, 0, 5, 4);
                filters.Add(kind, button);
                filterBar.Children.Add(button);
            }
            Place(layout, filterBar, 2);

            results = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Ui.Ink,
                Padding = new Thickness(0),
                ItemContainerStyle = MakeResultStyle()
            };
            AutomationProperties.SetName(results, "일정·할 일 검색 결과");
            ScrollViewer.SetHorizontalScrollBarVisibility(results, ScrollBarVisibility.Disabled);
            results.MouseDoubleClick += delegate
            {
                var row = results.ContainerFromElement(Mouse.DirectlyOver as DependencyObject);
                if (row != null)
                    OpenSelected();
            };
            var resultArea = new Grid();
            resultArea.Children.Add(results);
            empty = Ui.Text("", 14, Ui.Dim);
            empty.TextWrapping = TextWrapping.Wrap;
            empty.TextAlignment = TextAlignment.Center;
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.MaxWidth = 390;
            resultArea.Children.Add(empty);
            Place(layout, resultArea, 3);

            status = Ui.Text("", 11, Ui.Dim);
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            Place(layout, status, 4);
            panel.Child = layout;
            Content = panel;

            searchTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(100)
            };
            searchTimer.Tick += delegate { searchTimer.Stop(); Search(); };
            query.TextChanged += delegate { UpdateQuery(); };
            cloud.Changed += OnDataChanged;
            planner.Changed += OnDataChanged;
            preferences.Changed += OnLayoutChanged;
            PreviewKeyDown += OnWindowKeyDown;
            Closing += delegate(object sender, CancelEventArgs e)
            {
                if (!exiting)
                {
                    e.Cancel = true;
                    Hide();
                }
            };
            SetFilter(SearchSource.All);
        }

        internal void Open(string initialQuery)
        {
            if (initialQuery != null)
            {
                SetFilter(SearchSource.All);
                query.Text = initialQuery;
            }
            if (!IsVisible)
            {
                FitWindow();
                Show();
            }
            if (WindowState == WindowState.Minimized)
                WindowState = WindowState.Normal;
            Activate();
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                query.Focus();
                query.SelectAll();
            }));
            UpdateQuery();
        }

        private CalendarAudience displayedAudience;
        private int displayedDisclosureVersion;
        private void OnLayoutChanged(object sender, EventArgs args)
        {
            if (IsVisible) FitWindow();
            if (displayedAudience != preferences.Size.Audience) UpdateQuery();
        }

        private void FitWindow()
        {
            var bounds = DesktopLayout.Search(SystemParameters.WorkArea, preferences.Size);
            Width = bounds.Width;
            Height = bounds.Height;
            Left = bounds.Left;
            Top = bounds.Top;
        }

        private void OnDataChanged(object sender, EventArgs args) { if (IsVisible) UpdateQuery(); }

        private void SetFilter(SearchSource selected)
        {
            filter = selected;
            displayedQuery = null;
            foreach (var choice in filters)
            {
                var active = choice.Key == selected;
                choice.Value.Background = active ? Ui.Accent : Ui.Raised;
                choice.Value.Foreground = active ? Ui.AccentInk : Ui.Dim;
            }
            UpdateQuery();
        }

        private void UpdateQuery()
        {
            searchTimer.Stop();
            CancelSearch();
            if (displayedAudience != preferences.Size.Audience || displayedDisclosureVersion != cloud.DisclosureVersion)
            {
                displayedDisclosureVersion = cloud.DisclosureVersion;
                displayedAudience = preferences.Size.Audience;
                ShowEmpty("");
            }
            placeholder.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (String.IsNullOrWhiteSpace(query.Text))
                ShowEmpty("");
            else if (IsVisible)
                searchTimer.Start();
        }

        private void Search()
        {
            var request = new CancellationTokenSource();
            activeSearch = request;
            var view=preferences.Size.Audience;
            var phrase = query.Text;
            var local = LocalEvents != null ? LocalEvents(phrase) : UnifiedSearch.LocalEvents(planner, phrase, DateTime.Today, DateTime.Today);
            var events = local.Concat(cloud.Events).Where(e => CalendarVisibility.Details(view, e)).ToArray();
            var tasks=planner.Tasks.Where(t=>CalendarVisibility.Includes(view,t.Activity)).ToArray();
            var source = filter;
            var meetings=view==CalendarAudience.Life?new MeetingRecord[0]:planner.WorkMeetingsFor(cloud.Events);
            Task.Run(() => UnifiedSearch.Find(events, tasks, source, phrase, request.Token, meetings,view==CalendarAudience.Life?null:ArchiveRoot), request.Token).ContinueWith(task =>
            {
                Dispatcher.BeginInvoke(new Action(() => ApplySearch(request, phrase, task)));
            }, TaskScheduler.Default);
        }

        private void ApplySearch(CancellationTokenSource request, string phrase, Task<UnifiedResult> search)
        {
            try
            {
                var failed = search.Exception;
                if (exiting || !ReferenceEquals(request, activeSearch))
                    return;
                activeSearch = null;
                if (failed != null)
                {
                    ShowEmpty("검색어를 처리하지 못했어요.");
                    return;
                }
                if (search.IsCanceled)
                    return;

                var found = search.Result;
                if (found.Hits.Length == 0)
                {
                    ShowEmpty("일치하는 결과가 없어요.");
                    return;
                }
                results.Items.Clear();
                foreach (var hit in found.Hits)
                    results.Items.Add(MakeResult(hit));
                displayedQuery = phrase;
                empty.Visibility = Visibility.Collapsed;
                results.Visibility = Visibility.Visible;
                results.SelectedIndex = 0;
                status.Text = (found.Hits.Length == found.Count
                    ? String.Format(CultureInfo.InvariantCulture, "결과 {0}건", found.Count)
                    : String.Format(CultureInfo.InvariantCulture, "결과 {0}건 · {1}건 표시", found.Count, found.Hits.Length))
                    + "   ·   Enter 열기";
            }
            finally
            {
                request.Dispose();
            }
        }

        private void ShowEmpty(string message)
        {
            displayedQuery = null;
            results.Items.Clear();
            results.Visibility = Visibility.Collapsed;
            empty.Text = message;
            empty.Visibility = Visibility.Visible;
            status.Text = "";
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Hide();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && (query.IsKeyboardFocusWithin || results.IsKeyboardFocusWithin))
            {
                OpenSelected();
                e.Handled = true;
            }
            else if (query.IsKeyboardFocusWithin && results.Items.Count > 0 && (e.Key == Key.Up || e.Key == Key.Down))
            {
                results.SelectedIndex = Math.Max(0, Math.Min(results.Items.Count - 1,
                    results.SelectedIndex + (e.Key == Key.Down ? 1 : -1)));
                results.ScrollIntoView(results.SelectedItem);
                e.Handled = true;
            }
        }

        private void OpenSelected()
        {
            var row = results.SelectedItem as ListBoxItem;
            if (row == null || displayedQuery != query.Text)
                return;
            var hit = (UnifiedHit)row.Tag;
            if (OpenHit!=null) { OpenHit(hit);return; }
            if (hit.Event != null)
            {
                if (hit.Event.IsLocal)
                    editor.Appointment(hit.Event.Start.Date, hit.Event.Id);
                else
                    RecordDetails.Show(this, hit.Event, preferences);
                return;
            }
            if (hit.Task != null)
                editor.Task(hit.Task.Id);
        }

        private static ListBoxItem MakeResult(UnifiedHit hit)
        {
            var name = Ui.Text(hit.Name, 13, Ui.Ink, true);
            name.TextWrapping = TextWrapping.Wrap;
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            name.LineHeight = 19;
            name.MaxHeight = 2 * name.LineHeight;
            var metadata = Ui.Text(UnifiedSearch.Join(hit.Label, hit.Location), 11, Ui.Dim);
            metadata.Margin = new Thickness(0, 2, 0, 0);
            metadata.TextTrimming = TextTrimming.CharacterEllipsis;
            var content = new StackPanel();
            content.Children.Add(name);
            content.Children.Add(metadata);
            if (!String.IsNullOrWhiteSpace(hit.Excerpt))
            {
                var excerpt = Ui.Text(hit.Excerpt, 12, Ui.Dim);
                excerpt.Margin = new Thickness(0, 3, 0, 0);
                excerpt.TextTrimming = TextTrimming.CharacterEllipsis;
                content.Children.Add(excerpt);
            }
            var item = new ListBoxItem { Content = content, Tag = hit, ToolTip = hit.FilePath ?? hit.Name };
            AutomationProperties.SetName(item, UnifiedSearch.Join(hit.Name, hit.Label, hit.Location, hit.Excerpt));
            return item;
        }

        private static Style MakeResultStyle()
        {
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(11, 7, 11, 8)));
            style.Setters.Add(new Setter(Control.MarginProperty, new Thickness(0, 0, 0, 4)));
            var chrome = new FrameworkElementFactory(typeof(Border), "Result");
            chrome.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
            chrome.SetValue(Border.BackgroundProperty, Ui.Raised);
            chrome.SetBinding(Border.PaddingProperty, Ui.FromParent("Padding"));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
            chrome.AppendChild(presenter);
            var template = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = chrome };
            var selected = new Trigger { Property = ListBoxItem.IsSelectedProperty, Value = true };
            selected.Setters.Add(new Setter(Border.BackgroundProperty, Ui.Hover, "Result"));
            template.Triggers.Add(selected);
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static void Place(Grid layout, UIElement control, int row)
        {
            Grid.SetRow(control, row);
            layout.Children.Add(control);
        }

        private void CancelSearch()
        {
            if (activeSearch == null)
                return;
            activeSearch.Cancel();
            activeSearch = null;
        }

        public void Dispose()
        {
            exiting = true;
            searchTimer.Stop();
            CancelSearch();
            cloud.Changed -= OnDataChanged;
            planner.Changed -= OnDataChanged;
            preferences.Changed -= OnLayoutChanged;
            if (IsLoaded)
                Close();
        }

    }
}
