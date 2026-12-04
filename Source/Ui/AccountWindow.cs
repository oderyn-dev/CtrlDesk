using System;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace WorkCalendar
{
    internal sealed class AccountWindow : Window, IDisposable
    {
        private readonly CloudLibrary cloud;
        private readonly DesktopPreferences preferences;
        private readonly TextBlock status;
        private readonly TextBlock message;
        private readonly Button choose;
        private readonly Button connect;
        private readonly Button disconnect;
        private bool exiting;

        internal AccountWindow(CloudLibrary cloud, DesktopPreferences preferences)
        {
            this.cloud = cloud;
            this.preferences = preferences;
            Title = "Google 일정";
            WindowStyle = WindowStyle.ToolWindow;
            ResizeMode = ResizeMode.NoResize;
            Background = Ui.Surface;
            FormControls.StyleScrolling(this);
            WindowStartupLocation = WindowStartupLocation.Manual;
            FontFamily = Ui.Typeface;
            var panel = new StackPanel { Margin = new Thickness(17, 12, 17, 12) };
            panel.Children.Add(Ui.Text("Google 일정 연결", 20, Ui.Ink, true));
            status = Ui.Text("", 12, Ui.Accent);
            status.TextWrapping = TextWrapping.Wrap;
            status.Margin = new Thickness(0, 8, 0, 10);
            panel.Children.Add(status);
            var hint = Ui.Text("Google Cloud에서 내려받은 데스크톱용 OAuth JSON을 선택하고, 일정을 읽을 Google 계정에 로그인하세요.", 12, Ui.Dim);
            hint.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(hint);
            var buttons = new WrapPanel { Margin = new Thickness(0, 11, 0, 8) };
            choose = Ui.Button("OAuth JSON 선택", delegate { Configure(); }, Ui.Raised, Ui.Ink);
            connect = Ui.Button("연결", async delegate
            {
                message.Text = "";
                if (cloud.Google.Busy) cloud.Google.Cancel();
                else await cloud.Connect();
            }, Ui.Accent, Ui.AccentInk);
            disconnect = Ui.Button("연결 해제", delegate { Apply(cloud.Disconnect); }, null, Ui.Dim);
            foreach (var button in new[] { choose, connect, disconnect })
            {
                button.Margin = new Thickness(0, 0, 6, 5);
                button.FontSize = 12;
                buttons.Children.Add(button);
            }
            panel.Children.Add(buttons);
            message = Ui.Text("", 11, Ui.Dim);
            message.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(message);
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { Hide(); e.Handled = true; }
            };
            Closing += delegate(object sender, CancelEventArgs e)
            {
                if (!exiting) { e.Cancel = true; Hide(); }
            };
            cloud.Changed += OnChanged;
            OnChanged(this, EventArgs.Empty);
        }

        internal void Open()
        {
            if (!IsVisible)
            {
                var bounds = DesktopLayout.Search(SystemParameters.WorkArea, preferences.Size, 240);
                Width = bounds.Width;
                Height = bounds.Height;
                Left = bounds.Left;
                Top = bounds.Top;
                Show();
            }
            Activate();
        }

        private void Configure()
        {
            var picker = new OpenFileDialog
            {
                Filter = "Google OAuth 설정 파일 (*.json)|*.json", CheckFileExists = true,
                Title = "Google OAuth 데스크톱 앱 JSON 선택"
            };
            if (picker.ShowDialog(this) == true)
                Apply(() => cloud.ConfigureGoogle(picker.FileName));
        }

        private void Apply(Action action)
        {
            message.Text = "";
            try { action(); }
            catch (CloudRequestException e) { message.Text = e.Message; }
            catch (IOException) { message.Text = "설정 파일을 읽거나 저장하지 못했어요."; }
            catch (UnauthorizedAccessException) { message.Text = "설정 파일에 액세스할 수 없어요."; }
            catch (CryptographicException) { message.Text = "이 PC에서 연결 설정을 보호하지 못했어요."; }
        }

        private void OnChanged(object sender, EventArgs args)
        {
            status.Text = cloud.Google.Status;
            choose.IsEnabled = !cloud.Google.Busy;
            choose.Content = cloud.Google.Configured ? "설정 파일 변경" : "OAuth JSON 선택";
            choose.Background = cloud.Google.Configured ? Ui.Raised : Ui.Accent;
            choose.Foreground = cloud.Google.Configured ? Ui.Ink : Ui.AccentInk;
            connect.Visibility = cloud.Google.Configured ? Visibility.Visible : Visibility.Collapsed;
            connect.Content = cloud.Google.Busy ? "취소" : cloud.Google.Connected ? "다시 연결" : "연결";
            disconnect.Visibility = cloud.Google.Connected && !cloud.Google.Busy ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Dispose()
        {
            exiting = true;
            cloud.Changed -= OnChanged;
            if (IsLoaded) Close();
        }
    }
}
