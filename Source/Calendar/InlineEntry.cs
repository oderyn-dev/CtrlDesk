using System;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed class InlineEntry : Border
    {
        private string name;
        private string placeholder;
        private readonly Action<string> save;
        private readonly Action finish;
        private readonly Action returnFocus, errorChanged;
        private string help;
        private readonly bool keepText;
        private readonly Action<string> onInput;
        private readonly double fieldHeight;
        private readonly Grid line;
        private readonly TextBox embedded;
        private readonly TextBlock error;
        private Window keyboardWindow;
        private TextBox desktopInput;

        internal InlineEntry(string name, string placeholder, string initial, double fieldHeight,
            Action<string> save, Action finish = null, string help = "Enter 저장, Esc 취소", bool keepText = false,
            Action<string> onInput = null, Action returnFocus = null, Action errorChanged = null)
        {
            this.name = name;
            this.placeholder = placeholder;
            this.fieldHeight = fieldHeight;
            this.save = save;
            this.finish = finish;
            this.returnFocus = returnFocus;
            this.errorChanged = errorChanged;
            this.help = help;
            this.keepText = keepText;
            this.onInput = onInput;
            var body = new StackPanel();
            line = MakeLine(initial, out embedded);
            body.Children.Add(line);
            error = Ui.Text("", 10, Ui.Warning);
            error.TextWrapping = TextWrapping.Wrap;
            error.Margin = new Thickness(4, 1, 4, 3);
            error.Visibility = Visibility.Collapsed;
            body.Children.Add(error);
            Child = body;
            AutomationProperties.SetName(this, name);
            Loaded += delegate { embedded.Focusable = Window.GetWindow(this) != null; };
            Unloaded += delegate { CloseKeyboard(true); };
            PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (Window.GetWindow(this) != null) return;
                e.Handled = true;
                Begin();
            };
        }

        internal void Begin()
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
            {
                if (!IsLoaded || !IsVisible) return;
                if (Window.GetWindow(this) != null)
                {
                    embedded.Focus();
                    embedded.SelectAll();
                }
                else
                    OpenDesktopInput();
            }));
        }

        internal void SetPrompt(string label, string hint, string description)
        {
            name = label;
            placeholder = hint;
            help = description;
            AutomationProperties.SetName(this, label);
            AutomationProperties.SetName(embedded, label);
            AutomationProperties.SetHelpText(embedded, description);
            ((TextBlock)line.Children[1]).Text = hint;
        }

        internal string ErrorMessage { get { return error.Visibility == Visibility.Visible ? error.Text : null; } }

        internal bool Editing { get { return keyboardWindow != null || embedded.IsKeyboardFocusWithin; } }

        internal bool IsEmpty
        {
            get { return embedded.Text.Trim().Length == 0 && (desktopInput == null || desktopInput.Text.Trim().Length == 0); }
        }

        internal void SetText(string value)
        {
            value = value ?? "";
            if (embedded.Text != value) embedded.Text = value;
            if (desktopInput != null && desktopInput.Text != value) desktopInput.Text = value;
        }

        private Grid MakeLine(string text, out TextBox input)
        {
            var grid = new Grid { Height = fieldHeight };
            var box = new TextBox
            {
                Text = text ?? "", Background = Ui.Raised, Foreground = Ui.Ink, CaretBrush = Ui.Accent,
                FontFamily = Ui.Typeface, FontSize = fieldHeight < 27 ? 11 : 12,
                BorderBrush = Ui.Line, BorderThickness = new Thickness(1), Padding = new Thickness(7, 0, 7, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden
            };
            AutomationProperties.SetName(box, name);
            AutomationProperties.SetHelpText(box, help);
            var hint = Ui.Text(placeholder, fieldHeight < 27 ? 10 : 11, Ui.Dim);
            hint.Margin = new Thickness(8, 0, 4, 1);
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.IsHitTestVisible = false;
            hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            // Let the IME own Enter and Escape until it has committed or cancelled the composing text.
            bool composing = false;
            TextCompositionEventHandler started = delegate { composing = true; };
            TextCompositionEventHandler ended = delegate { composing = false; };
            box.AddHandler(TextCompositionManager.PreviewTextInputStartEvent, started, true);
            box.AddHandler(TextCompositionManager.PreviewTextInputUpdateEvent, started, true);
            box.AddHandler(TextCompositionManager.PreviewTextInputEvent, ended, true);
            box.LostKeyboardFocus += delegate { composing = false; };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e) { if (!composing) HandleKey(sender, e); };
            box.IsKeyboardFocusWithinChanged += delegate
            {
                if (error == null || error.Visibility != Visibility.Visible)
                    box.BorderBrush = box.IsKeyboardFocusWithin ? Ui.Accent : Ui.Line;
                if (!box.IsKeyboardFocusWithin && box == embedded && keyboardWindow == null) DismissIfEmpty();
            };
            box.TextChanged += delegate
            {
                hint.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                ClearError();
                if (onInput != null) onInput(box.Text);
            };
            grid.Children.Add(box);
            grid.Children.Add(hint);
            input = box;
            return grid;
        }

        private void OpenDesktopInput()
        {
            if (keyboardWindow != null)
            {
                keyboardWindow.Activate();
                return;
            }
            var source = PresentationSource.FromVisual(line);
            if (source == null || line.ActualWidth <= 0 || line.ActualHeight <= 0) return;
            var transform = source.CompositionTarget.TransformFromDevice;
            var point = transform.Transform(line.PointToScreen(new Point(0, 0)));
            var inputHost = MakeLine(embedded.Text, out desktopInput);
            var box = desktopInput;
            var window = new Window
            {
                Title = name, Width = line.ActualWidth, Height = line.ActualHeight,
                Left = point.X, Top = point.Y, WindowStartupLocation = WindowStartupLocation.Manual,
                WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, ShowActivated = true, Topmost = true,
                Background = Ui.Raised, Content = inputHost
            };
            keyboardWindow = window;
            line.LayoutUpdated += FollowDesktopField;
            window.Deactivated += delegate
            {
                if (keyboardWindow != window) return;
                CloseKeyboard(true);
                DismissIfEmpty();
            };
            window.Closed += delegate
            {
                line.LayoutUpdated -= FollowDesktopField;
                if (keyboardWindow != window) return;
                keyboardWindow = null;
                desktopInput = null;
                embedded.Text = box.Text;
            };
            window.Show();
            window.Activate();
            box.Focus();
            Keyboard.Focus(box);
            box.SelectAll();
        }

        private void FollowDesktopField(object sender, EventArgs e)
        {
            var window = keyboardWindow;
            var source = PresentationSource.FromVisual(line);
            if (window == null || !window.IsVisible || source == null || line.ActualWidth < 1) return;
            var point = source.CompositionTarget.TransformFromDevice.Transform(line.PointToScreen(new Point()));
            if (Math.Abs(window.Left - point.X) > .5) window.Left = point.X;
            if (Math.Abs(window.Top - point.Y) > .5) window.Top = point.Y;
            if (Math.Abs(window.Width - line.ActualWidth) > .5) window.Width = line.ActualWidth;
        }

        private void HandleKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            e.Handled = true;
            var input = (TextBox)sender;
            if (e.Key == Key.Escape)
            {
                CloseKeyboard(false);
                embedded.Clear();
                ClearError();
                if (finish != null) finish();
                if (returnFocus != null) returnFocus();
                return;
            }
            try
            {
                save(input.Text);
            }
            catch (PlannerInputException ex) { ShowError(ex.Message); return; }
            catch (IOException) { ShowError("이 PC에 저장할 수 없어요."); return; }
            catch (UnauthorizedAccessException) { ShowError("저장 폴더를 열 수 없어요."); return; }
            ClearError();
            if (keepText)
            {
                embedded.Text = input.Text;
                input.SelectAll();
                return;
            }
            input.Clear();
            embedded.Clear();
            if (finish != null)
            {
                CloseKeyboard(false);
                finish();
                if (returnFocus != null) returnFocus();
            }
        }

        // A temporary entry (one that closes itself when done) goes away when the user clicks elsewhere without typing.
        private void DismissIfEmpty()
        {
            if (finish == null || keepText || embedded.Text.Trim().Length > 0) return;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate
            {
                if (keyboardWindow != null || embedded.IsKeyboardFocusWithin || embedded.Text.Trim().Length > 0) return;
                ClearError();
                finish();
            }));
        }

        private void ShowError(string message)
        {
            error.Text = message;
            error.Visibility = Visibility.Visible;
            embedded.BorderBrush = Ui.Warning;
            if (desktopInput != null) desktopInput.BorderBrush = Ui.Warning;
            if (errorChanged != null) errorChanged();
        }

        private void ClearError()
        {
            if (error == null) return;
            bool shown = error.Visibility == Visibility.Visible;
            error.Visibility = Visibility.Collapsed;
            embedded.BorderBrush = embedded.IsKeyboardFocusWithin ? Ui.Accent : Ui.Line;
            if (desktopInput != null) desktopInput.BorderBrush = desktopInput.IsKeyboardFocusWithin ? Ui.Accent : Ui.Line;
            if (shown && errorChanged != null) errorChanged();
        }

        internal void CloseKeyboard(bool preserveDraft)
        {
            var window = keyboardWindow;
            if (window == null) return;
            if (preserveDraft && desktopInput != null)
                embedded.Text = desktopInput.Text;
            keyboardWindow = null;
            desktopInput = null;
            window.Close();
        }
    }
}
