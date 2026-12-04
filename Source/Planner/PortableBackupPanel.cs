using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Microsoft.Win32;

namespace CtrlDesk
{
    internal sealed class PortableBackupPanel : StackPanel
    {
        private readonly PlannerStore store;
        private readonly FolderArchive archive;
        private readonly Button export, choose, restore;
        private readonly TextBlock summary = Ui.Text("", 12, Ui.Ink);
        private readonly TextBlock details = Ui.Text("", 11, Ui.Dim);
        private readonly Expander missing = new Expander { Visibility = Visibility.Collapsed };
        private readonly TextBox missingList = new TextBox { IsReadOnly = true, AcceptsReturn = true, MaxHeight = 115,
            TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        private PortableBackup selected;
        private bool busy;
        internal Task Operation { get; private set; }

        internal PortableBackupPanel(PlannerStore store, FolderArchive archive)
        {
            this.store = store;
            this.archive = archive;
            Children.Add(CalculatorUi.Paragraph("일정·할 일·회의록과 이력 폴더의 파일을 ZIP 하나로 옮깁니다. 계정 연결과 API 키는 각 PC에서 설정하세요.", 12, Ui.Dim));
            var actions = new WrapPanel { Margin = new Thickness(0,7,0,3) };
            export = Ui.Button("백업 만들기", delegate
            {
                var dialog = new SaveFileDialog { Title = "도면 포함 백업 저장", Filter = "CtrlDesk 백업 (*.zip)|*.zip",
                    FileName = "CtrlDesk-업무기록-" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".zip" };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true) Operation = ExportFile(dialog.FileName);
            }, Ui.Raised);
            choose = Ui.Button("백업 가져오기", delegate
            {
                var dialog = new OpenFileDialog { Title = "가져올 CtrlDesk 백업 선택", Filter = "CtrlDesk 백업 (*.zip;*.json)|*.zip;*.json", CheckFileExists = true };
                if (dialog.ShowDialog(Window.GetWindow(this)) == true) Operation = PreviewFile(dialog.FileName);
            }, Ui.Raised);
            foreach (var b in new[] { export, choose }) { b.Margin = new Thickness(0,0,6,4); actions.Children.Add(b); }
            Children.Add(actions);
            summary.TextWrapping = details.TextWrapping = TextWrapping.Wrap;
            AutomationProperties.SetName(summary,"백업 결과");
            AutomationProperties.SetName(details,"백업 내용");
            Children.Add(summary);
            Children.Add(details);
            missing.Content = missingList;
            missing.Foreground = Ui.Ink;
            missingList.Background = Ui.Raised;
            missingList.Foreground = Ui.Ink;
            Children.Add(missing);
            restore = Ui.Button("이 PC에 복원", delegate { Operation = RestoreSelected(); }, Ui.Accent, Ui.AccentInk);
            restore.HorizontalAlignment = HorizontalAlignment.Left;
            restore.Margin = new Thickness(0,5,0,4);
            restore.Visibility = Visibility.Collapsed;
            Children.Add(restore);
        }

        private void Busy(bool value)
        {
            busy = value;
            choose.IsEnabled = export.IsEnabled = restore.IsEnabled = !value;
        }

        internal async Task ExportFile(string destination)
        {
            if (busy) return;
            Busy(true);
            selected = null;
            restore.Visibility = Visibility.Collapsed;
            details.Text = "";
            Missing(new string[0]);
            summary.Text = "도면과 기록을 백업하는 중…";
            try
            {
                var result = await PortableBackup.ExportAsync(store, archive, destination);
                summary.Text = "백업 저장됨 · " + Path.GetFileName(destination);
                details.Text = result.Counts + "\n" + result.Contents;
                Missing(result.Catalog.Missing);
            }
            catch (Exception e) { summary.Text = "백업을 저장하지 못했습니다. " + e.Message; }
            finally { Busy(false); }
        }

        internal async Task PreviewFile(string source)
        {
            if (busy) return;
            Busy(true);
            selected = null;
            restore.Visibility = Visibility.Collapsed;
            details.Text = "";
            Missing(new string[0]);
            summary.Text = "백업 목록을 확인하는 중…";
            try
            {
                selected = await Task.Run(() => PortableBackup.Inspect(source));
                summary.Text = Path.GetFileName(source) + "\n" + selected.Counts;
                details.Text = selected.Contents + "\n같은 기록 ID는 이 PC의 내용을 유지합니다. 같은 이름의 다른 파일은 새 이름으로 보관합니다.";
                if (selected.Catalog.Version == 0) details.Text += "\n이력 폴더에 미리 복사한 도면은 같은 판본일 때 연결됩니다.";
                Missing(selected.Catalog.Missing);
                restore.Visibility = Visibility.Visible;
            }
            catch (Exception e) { summary.Text = "백업을 열 수 없습니다. " + e.Message; }
            finally { Busy(false); }
        }

        private void Missing(string[] names)
        {
            missing.Visibility = names.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            missing.IsExpanded = false;
            missing.Header = "포함되지 않은 고정 판본 " + names.Length + "건";
            missingList.Text = String.Join(Environment.NewLine,names);
        }

        private async Task RestoreSelected()
        {
            if (busy || selected == null) return;
            Busy(true);
            summary.Text = "보관 파일을 확인하고 복원하는 중…";
            try
            {
                var result = await selected.RestoreAsync(store, archive);
                summary.Text = "복원 완료 · 기록 반영 " + result.Records + "건 · 파일 추가 " + result.Added + "개 · 기존 파일 재사용 " + result.Reused + "개";
                details.Text = selected.Contents + (result.Renamed == 0 ? "" : "\n같은 이름의 다른 파일 " + result.Renamed + "개를 구분해 보관했습니다.");
                if (selected.Catalog.Version == 0) details.Text += "\n기존 이력에서 같은 판본 " + result.Reconnected + "개 연결";
                Missing(selected.Catalog.Version == 0 ? result.Unresolved : selected.Catalog.Missing);
                selected = null;
                restore.Visibility = Visibility.Collapsed;
            }
            catch (Exception e) { summary.Text = "복원하지 못했습니다. " + e.Message; }
            finally { Busy(false); }
        }
    }
}
