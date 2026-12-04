using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace CtrlDesk
{
    internal sealed class DrawingRelinkWindow : Window
    {
        private readonly PlannerStore planner;
        private readonly FolderArchive archive;
        private readonly string meetingId;
        private readonly MeetingEvidence original;
        private readonly Action<MeetingEvidence> opened;
        private readonly ListBox paths = new ListBox();
        private readonly TextBlock summary = Ui.Text("", 12, Ui.Dim);
        private readonly TextBlock storage = Ui.Text("", 12, Ui.Dim);
        private readonly Button confirm, changeFolder, changeFile;
        private CancellationTokenSource operation;
        private bool connecting, closed;
        private string folder;
        internal Func<string> PickFolder, PickFile;
        internal Task Pending { get; private set; }

        internal DrawingRelinkWindow(PlannerStore planner, FolderArchive archive, string meetingId,
            MeetingEvidence original, string reason, Action<MeetingEvidence> opened)
        {
            this.planner = planner;
            this.archive = archive;
            this.meetingId = meetingId;
            this.original = original;
            this.opened = opened;
            Title = "도면 다시 연결 · CtrlDesk";
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Width = Math.Min(495, SystemParameters.WorkArea.Width);
            Height = Math.Min(399, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(350, Width);
            MinHeight = Math.Min(315, Height);
            FontFamily = Ui.Typeface;
            Background = Ui.Surface;
            Foreground = Ui.Ink;
            Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var layout = new DockPanel { Margin = new Thickness(18, 14, 18, 14) };
            var header = new StackPanel();
            var title = Ui.Text(original.FileName, 17, Ui.Ink, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            title.ToolTip = original.FileName;
            header.Children.Add(title);
            var locator = String.Join("   ·   ", new[]{original.Revision, original.Location,
                original.PdfPage.HasValue ? "PDF " + original.PdfPage.Value + "쪽" : null}.Where(x => !String.IsNullOrWhiteSpace(x)));
            if (locator.Length > 0) header.Children.Add(Ui.Text(locator, 13, Ui.Accent));
            var problem = Ui.Text(reason, 13, Ui.Ink);
            problem.TextWrapping = TextWrapping.Wrap;
            problem.Margin = new Thickness(0,8,0,2);
            header.Children.Add(problem);
            var tools = new WrapPanel { Margin = new Thickness(0,6,0,4) };
            PickFolder = ChooseFolder;
            PickFile = ChooseFile;
            changeFolder = Ui.Button("폴더 선택…", delegate { var p = PickFolder(); if (p != null) StartSearch(p, false); }, Ui.Raised, Ui.Ink);
            changeFile = Ui.Button("파일 선택…", delegate { var p = PickFile(); if (p != null) StartSearch(p, true); }, Ui.Raised, Ui.Ink);
            changeFile.Margin = new Thickness(7,0,0,0);
            tools.Children.Add(changeFolder);
            tools.Children.Add(changeFile);
            changeFile.ToolTip = "이름을 바꾼 파일도 직접 선택할 수 있습니다.";
            header.Children.Add(tools);
            summary.TextWrapping = TextWrapping.Wrap;
            summary.Margin = new Thickness(0,4,0,7);
            header.Children.Add(summary);
            DockPanel.SetDock(header,Dock.Top);
            layout.Children.Add(header);
            var bottom = new StackPanel();
            storage.TextWrapping = TextWrapping.Wrap;
            storage.Margin = new Thickness(0,5,0,0);
            bottom.Children.Add(storage);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0,8,0,0) };
            actions.Children.Add(Ui.Button("취소", delegate { Close(); }, Ui.Raised, Ui.Ink));
            confirm = Ui.Button("연결하고 열기", delegate { ConnectSelected(); }, Ui.Accent, Ui.Surface);
            confirm.Margin = new Thickness(8,0,0,0);
            confirm.IsDefault = true;
            confirm.IsEnabledChanged += delegate { confirm.Opacity = confirm.IsEnabled ? 1 : 0.45; };
            confirm.IsEnabled = false;
            actions.Children.Add(confirm);
            bottom.Children.Add(actions);
            DockPanel.SetDock(bottom,Dock.Bottom);
            layout.Children.Add(bottom);
            paths.FontFamily = Ui.Typeface;
            paths.Background = Ui.Surface;
            paths.Foreground = Ui.Ink;
            paths.BorderBrush = Ui.Line;
            paths.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(paths,ScrollBarVisibility.Disabled);
            AutomationProperties.SetName(paths, "회의 당시 판본과 일치하는 파일");
            paths.SelectionChanged += delegate { ShowSelection(); };
            paths.PreviewKeyDown += delegate(object sender,KeyEventArgs e) {
                if (e.Key == Key.Enter && confirm.IsEnabled) { e.Handled = true; ConnectSelected(); }
            };
            layout.Children.Add(paths);
            Content = layout;
            Loaded += delegate { StartSearch(archive.Root,false); };
            Closed += delegate { closed = true; if (operation != null) operation.Cancel(); };
            PreviewKeyDown += delegate(object sender,KeyEventArgs e) { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        }

        private string ChooseFolder()
        {
            return FolderPicker.Choose(new WindowInteropHelper(this).Handle, folder, "같은 이름의 도면을 찾을 폴더 선택");
        }

        private string ChooseFile()
        {
            var dialog = new OpenFileDialog { Title = "회의 당시 도면 선택", CheckFileExists = true };
            if (Directory.Exists(folder)) dialog.InitialDirectory = folder;
            return dialog.ShowDialog(this) == true ? dialog.FileName : null;
        }

        private void StartSearch(string location, bool file)
        {
            if (closed || connecting) return;
            if (operation != null) operation.Cancel();
            var request = operation = new CancellationTokenSource();
            paths.Items.Clear();
            storage.Text = "";
            confirm.IsEnabled = false;
            folder = file ? Path.GetDirectoryName(location) : location;
            summary.Foreground = Ui.Dim;
            summary.Text = "회의 당시 판본과 대조하는 중…";
            Pending = Dispatcher.InvokeAsync(() => Search(location, file, request)).Task.Unwrap();
        }

        private async Task Search(string location, bool file, CancellationTokenSource request)
        {
            try
            {
                var result = await Task.Run(() => {
                    if (!file) return DrawingFiles.Search(location,original,request.Token);
                    var selected = new DrawingMatches();
                    using (DrawingFiles.OpenVerified(original,location,request.Token)) selected.Paths.Add(Path.GetFullPath(location));
                    return selected;
                }, request.Token);
                if (request.IsCancellationRequested || closed) return;
                foreach (var path in result.Paths)
                {
                    var basePath = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    var local = path.StartsWith(basePath,StringComparison.OrdinalIgnoreCase) ? path.Substring(basePath.Length) : Path.GetFileName(path);
                    local = local.Replace(Path.DirectorySeparatorChar.ToString(), "  ›  ");
                    var text = Ui.Text(local, 13, Ui.Ink);
                    text.TextWrapping = TextWrapping.Wrap;
                    text.Margin = new Thickness(4);
                    var row = new ListBoxItem { Content=text, Tag=path, ToolTip=path };
                    AutomationProperties.SetName(row,local);
                    paths.Items.Add(row);
                }
                summary.Text = result.Paths.Count == 0 ? "같은 판본을 찾지 못했습니다." :
                    result.Paths.Count == 1 ? "회의 당시 판본과 일치합니다." : "같은 판본 " + result.Paths.Count + "개 중 연결할 위치를 고르세요.";
                if (result.Different > 0) summary.Text += "   다른 판본 " + result.Different + "개";
                if (result.Unreadable > 0) summary.Text += "   읽기 실패 " + result.Unreadable + "곳";
                if (result.Paths.Count == 1) paths.SelectedIndex = 0;
                if (result.Paths.Count == 0) storage.Text = "폴더가 바뀌면 폴더를, 이름도 바뀌면 파일을 선택하세요.";
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (!DrawingFiles.ReadFailure(e) && !(e is PlannerInputException)) throw;
                if (!closed && !request.IsCancellationRequested)
                    ShowError(e is DrawingDifferentException ? "선택한 파일은 회의 당시 판본과 다릅니다." : "파일을 읽을 수 없습니다. 위치와 읽기 권한을 확인하세요.");
            }
            finally { Finish(request); }
        }

        private void ShowSelection()
        {
            var row = paths.SelectedItem as ListBoxItem;
            confirm.IsEnabled = row != null && !connecting;
            storage.Text = row == null ? "" : FolderArchive.IsWithin((string)row.Tag,archive.Root) ?
                "선택한 파일을 이 위치에서 연결합니다." : "선택한 파일의 사본을 회의 이력 폴더에 보관합니다.";
        }

        private void ConnectSelected()
        {
            var selected = paths.SelectedItem as ListBoxItem;
            if (selected == null || connecting) return;
            connecting = true;
            paths.IsEnabled = changeFile.IsEnabled = changeFolder.IsEnabled = confirm.IsEnabled = false;
            var request = operation = new CancellationTokenSource();
            summary.Text = "판본을 확인하고 연결하는 중…";
            var path = (string)selected.Tag;
            Pending = Dispatcher.InvokeAsync(() => Connect(path,request)).Task.Unwrap();
        }

        private async Task Connect(string selected, CancellationTokenSource request)
        {
            try
            {
                var linked = await DrawingFiles.Connect(planner,archive,meetingId,original,selected,request.Token);
                if (closed || request.IsCancellationRequested) return;
                Close();
                opened(linked);
            }
            catch (OperationCanceledException) { }
            catch (PlannerInputException e) { if (!closed) ShowError(e.Message); }
            catch (Exception e)
            {
                if (!DrawingFiles.ReadFailure(e)) throw;
                if (!closed) ShowError(e is DrawingDifferentException ? "선택한 파일의 내용이 바뀌었습니다. 파일을 다시 선택하세요." :
                    "연결 위치를 저장하지 못했습니다. 파일의 위치와 권한을 확인한 뒤 다시 시도하세요.");
            }
            finally
            {
                Finish(request);
                connecting = false;
                if (!closed) { paths.IsEnabled = changeFile.IsEnabled = changeFolder.IsEnabled = true; ShowSelection(); }
            }
        }

        private void ShowError(string text) { summary.Foreground = Ui.Warning; summary.Text = text; }
        private void Finish(CancellationTokenSource request)
        { if (operation == request) operation=null; request.Dispose(); }
    }
}
