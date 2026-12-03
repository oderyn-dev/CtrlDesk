using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace WorkCalendar
{
    // The desktop surface stays with Explorer. This window accepts normal keyboard/IME input
    // for longer records, and always returns to the date from which it was opened.
    internal sealed partial class ProjectDesk : Window
    {
        private readonly PlannerStore planner;
        private readonly FolderArchive archive;
        private readonly CloudLibrary cloud;
        private readonly AiAssistant ai;
        private readonly Action<DateTime> returnToDay;
        private readonly StackPanel page = new StackPanel();
        private readonly WrapPanel tabs = new WrapPanel();
        private readonly TextBlock status = Ui.Text("", 12, Ui.Warning);
        private DateTime day, returnDate;
        private string section, meetingId;
        private Action saveDraft;
        private Button saveMeetingButton;
        private static readonly RoutedCommand SaveMeetingCommand = new RoutedCommand();
        private bool dirty, filing;
        internal ProjectDesk(PlannerStore store, CloudLibrary calendars, FolderArchive files, AiAssistant assistant, Action<DateTime> calendar)
        {
            planner = store; cloud = calendars; archive = files; ai = assistant; returnToDay = calendar;
            Title = "CtrlDesk · 업무"; FontFamily = Ui.Typeface; Background = Ui.Surface; UseLayoutRounding = true;
            Width = Math.Min(792, SystemParameters.WorkArea.Width); Height = Math.Min(730, SystemParameters.WorkArea.Height);
            MinWidth = Math.Min(420, Width); MinHeight = Math.Min(340, Height);
            WindowStartupLocation = WindowStartupLocation.CenterScreen; Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            InputBindings.Add(new KeyBinding(SaveMeetingCommand, Key.Enter, ModifierKeys.Control));
            CommandBindings.Add(new CommandBinding(SaveMeetingCommand,
                delegate { if (saveMeetingButton != null) saveMeetingButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); },
                delegate(object sender, CanExecuteRoutedEventArgs e) { e.CanExecute = saveMeetingButton != null && !filing; }));
            var main = new DockPanel { Margin = new Thickness(20, 14, 20, 12) };
            var header = new DockPanel();
            var back = Ui.Button("달력으로", delegate { if (MayLeave()) { Hide(); returnToDay(returnDate); } }, null, Ui.Accent);
            DockPanel.SetDock(back,Dock.Right); header.Children.Add(back); header.Children.Add(tabs);
            DockPanel.SetDock(header,Dock.Top); main.Children.Add(header);
            status.TextWrapping = TextWrapping.Wrap; DockPanel.SetDock(status,Dock.Bottom); main.Children.Add(status);
            main.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = main;
            planner.Changed += OnPlannerChanged;
            Closed += delegate { planner.Changed -= OnPlannerChanged; };
            Closing += delegate(object sender, CancelEventArgs e) { if (!MayLeave()) e.Cancel = true; };
        }

        private void OnPlannerChanged(object sender, EventArgs args)
        {
            if (IsVisible && section == "업무 진척") Render();
        }

        internal void Open(string target, DateTime date, string id = null)
        {
            if (!MayLeave()) return;
            section = target; day = returnDate = date.Date; meetingId = id;
            Render(); if (!IsVisible) Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate();
        }

        private bool MayLeave()
        {
            if (filing) { status.Text = "자료를 보관하는 중입니다."; return false; }
            if (!dirty || saveDraft == null) return true;
            try { saveDraft(); dirty = false; return true; }
            catch (Exception e) { status.Foreground = Ui.Warning; status.Text = e.Message; return false; }
        }

        private void Render()
        {
            page.Children.Clear(); tabs.Children.Clear(); status.Text = ""; status.Foreground = Ui.Warning; dirty = false; saveDraft = null; saveMeetingButton = null;
            foreach (var name in new[] { "업무 진척", "회의·회신", "현장 인원", "자료 이력" })
            {
                var item = name;
                tabs.Children.Add(Ui.Button(item, delegate { if (MayLeave()) { section = item; Render(); } }, item == section ? Ui.Raised : null, item == section ? Ui.Accent : Ui.Dim));
            }
            if (section == "업무 진척") Progress();
            else if (section == "회의·회신") Meetings();
            else if (section == "현장 인원") Crew();
            else Files();
        }

        private void Heading(string title)
        {
            var h = Ui.Text(title, 20, Ui.Ink, true); h.TextWrapping = TextWrapping.Wrap;
            h.Margin = new Thickness(0, 17, 0, 8); page.Children.Add(h);
        }

        private void Hint(string text)
        {
            var hint = Ui.Text(text, 12, Ui.Dim); hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 4, 0, 5); page.Children.Add(hint);
        }

        private TextBox Field(string label, string value = "")
        {
            var box = CalculatorUi.Input(label, value ?? ""); page.Children.Add(CalculatorUi.Field(label, box)); return box;
        }

        private static Button ActionButton(string label, Action action, TextBlock message)
        {
            var button = Ui.Button(label, delegate
            {
                message.Foreground = Ui.Warning;
                try { action(); }
                catch (PlannerInputException e) { message.Text = e.Message; }
                catch (IOException e) { message.Text = e.Message; }
                catch (UnauthorizedAccessException e) { message.Text = e.Message; }
                catch (Win32Exception e) { message.Text = e.Message; }
            }, Ui.Raised);
            button.Margin = new Thickness(0,4,7,3); return button;
        }

        private DatePicker DateField(string label, DateTime? value)
        {
            var input = FormControls.Date(value);
            input.Width = 180; input.HorizontalAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(input, label); page.Children.Add(CalculatorUi.Field(label, input)); return input;
        }

        private void Meetings()
        {
            var records = planner.WorkMeetingsFor(cloud.Events);
            var all = planner.Events.Concat(cloud.Events).Where(e=>!CalendarVisibility.Personal(e.Activity)).Where(e => WorkClassification.ForTitle(e.Title,e.Category) == WorkCategory.Meeting || e.Activity == DesignActivity.CustomerMeeting ||
                e.Id == meetingId || records.Any(m => m.EventId == e.Id)).ToList();
            foreach (var record in records.Where(r => all.All(e => e.Id != r.EventId)))
                all.Add(new CalendarEntry { Id = record.EventId, Title = record.Title, Start = PlannerStore.ParseDay(record.Day), AllDay = true, Calendar = "회의 이력" });
            var selected = all.FirstOrDefault(e => e.Id == meetingId);
            if (selected == null)
            {
                Heading("회의와 회신");
                var add = Field("회의 제목");
                page.Children.Add(ActionButton(day.ToString("M월 d일") + " 회의 추가", delegate {
                    var item = new PlannerAppointment { Title = add.Text, Day = PlannerStore.DayKey(day), Category = WorkCategory.Meeting };
                    planner.Save(item); meetingId = item.Id; Render();
                }, status));
                var sorted = all.OrderBy(e => e.Start.Date < day ? 1 : 0).ThenBy(e => Math.Abs((e.Start.Date - day).Days)).ThenBy(e => e.Start).ToArray();
                if (sorted.Length == 0) Hint("날짜 칸에 입력한 회의가 여기에 표시됩니다.");
                foreach (var e in sorted)
                {
                    var entry = e; var m = planner.Meeting(e);
                    var caption = UnifiedSearch.Join(e.Start.ToString("yyyy.MM.dd"), e.Title, ReviewCaption(m));
                    var b = ActionButton(caption, delegate { meetingId = entry.Id; Render(); }, status);
                    b.HorizontalContentAlignment = HorizontalAlignment.Left; page.Children.Add(b);
                }
                return;
            }
            day = selected.Start.Date;
            var note = planner.Meeting(selected);
            var listButton = ActionButton("‹  회의 목록", delegate { if (MayLeave()) { meetingId = null; Render(); } }, status);
            listButton.HorizontalAlignment = HorizontalAlignment.Left; page.Children.Add(listButton);
            Heading(selected.Title);
            Hint(selected.Start.ToString("yyyy.MM.dd  ddd") + (selected.AllDay ? "  ·  종일" : "  ·  " + selected.Start.ToString("HH:mm")) + "  ·  " + selected.Calendar);
            var reviewStatus = ReviewCaption(note);
            if (reviewStatus.Length > 0) page.Children.Add(CalculatorUi.Paragraph(reviewStatus, 14, Ui.Accent));
            if (!String.IsNullOrWhiteSpace(note.Answer)) Hint("최근 답장   " + note.Answer);
            var project = CalculatorUi.Input("고객사 · 프로젝트", note.Project ?? "");
            var owner = CalculatorUi.Input("회신 담당자", note.Owner ?? "");
            page.Children.Add(CalculatorUi.Row(CalculatorUi.Field("고객사 · 프로젝트", project), CalculatorUi.Field("다음 담당자", owner)));
            DatePicker due; ComboBox revision;
            page.Children.Add(ReviewFields(note, out due, out revision));
            var question = Field("확인할 질문", note.Question);
            var answer = CalculatorUi.Input("받은 회신", "");
            page.Children.Add(CalculatorUi.Field("새로 받은 회신", answer));
            var receivedAt = AddReceiptTime();
            var drawings = CalculatorUi.Input("도면 기준값", note.DrawingValue ?? "");
            var sheet = CalculatorUi.Input("부하표 원문값", note.SheetValue ?? "");
            Action<string> commit = delegate(string decision)
            {
                note.Title = selected.Title; note.Day = PlannerStore.DayKey(day); note.Project = project.Text.Trim();
                note.DrawingValue = drawings.Text.Trim(); note.SheetValue = sheet.Text.Trim(); note.Owner = owner.Text.Trim();
                note.CheckDay = due.SelectedDate.HasValue ? PlannerStore.DayKey(due.SelectedDate.Value) : null;
                note.Question = question.Text.Trim();
                var evidence = decision != null || !String.IsNullOrWhiteSpace(answer.Text) ? SelectedEvidence(note, revision.Text) : null;
                note = planner.SaveMeetingReview(note, answer.Text, decision, evidence, receivedAt.Text);
                answer.Clear(); receivedAt.Clear(); dirty = false;
            };
            saveDraft = delegate { if (dirty) commit(null); };
            foreach (var field in new[] { drawings, sheet, project, owner, question, answer, receivedAt }) field.TextChanged += delegate { dirty = true; };
            due.SelectedDateChanged += delegate { dirty = true; };
            var commands = new WrapPanel();
            saveMeetingButton = ActionButton("회의 기록 저장", delegate { saveDraft(); Render(); status.Foreground = Ui.Accent; status.Text = "회의 기록을 저장했습니다."; }, status);
            saveMeetingButton.ToolTip = "회의 기록 저장 · Ctrl+Enter";
            AutomationProperties.SetAcceleratorKey(saveMeetingButton, "Ctrl+Enter");
            commands.Children.Add(saveMeetingButton);
            foreach (var choice in MeetingReview.Actions(note))
            {
                var action = choice;
                commands.Children.Add(ActionButton(MeetingReview.Label(action), delegate {
                    commit(action); Render(); status.Foreground = Ui.Accent; status.Text = MeetingReview.Label(action) + " 기록을 저장했습니다.";
                }, status));
            }
            if (ai != null) commands.Children.Add(ActionButton("AI에 회신 초안 작성", delegate {
                saveDraft();
                var evidence = String.Join("\n", (note.Files ?? new MeetingEvidence[0]).Select(f => f.FileName + " " + f.Revision + " " + f.Location));
                ai.OpenAssistant().Prepare("아래 회의 기록을 근거로 한국어·베트남어 확인 질문을 짧게 작성해 줘.\n" +
                    selected.Title + "\n도면 " + note.DrawingValue + " / 부하표 " + note.SheetValue + "\n" + note.Question + "\n" + evidence);
            }, status));
            page.Children.Add(commands);
            AddReviewHistory(note);
            page.Children.Add(CalculatorUi.Row(CalculatorUi.Field("도면 기준값 · 단위 포함", drawings), CalculatorUi.Field("부하표 원문값 · 단위 포함", sheet)));
            Heading("후속 조치");
            foreach(var id in note.ActionIds??new string[0])
            {
                var action=planner.Task(id);
                if(action!=null)AddActionRow(action);
            }
            var nextAction=Field("할 일로 보낼 조치");
            var actionDue=DateField("조치 마감일 · 선택",null);
            page.Children.Add(ActionButton("조치 추가", delegate {
                if(String.IsNullOrWhiteSpace(nextAction.Text))throw new PlannerInputException("조치할 내용을 입력하세요.");
                if(dirty)saveDraft();
                planner.AddMeetingAction(note,nextAction.Text,actionDue.SelectedDate);
                Render();status.Text="내 할 일과 업무 진척에 반영했습니다.";
            },status));
            Heading("회의에 고정한 판본");
            foreach (var f in note.Files ?? new MeetingEvidence[0])
            {
                var pinned = f;
                page.Children.Add(ActionButton(String.Join("   ", new[] { f.FileName, f.Revision, f.Location,
                    f.PdfPage.HasValue ? "PDF " + f.PdfPage.Value + "쪽" : null }.Where(v => !String.IsNullOrWhiteSpace(v))),
                    delegate { InspectEvidence(pinned); }, status));
            }
            var rev = CalculatorUi.Input("리비전", ""); var locator = CalculatorUi.Input("시트·쪽·행", "");
            var pdfPage = CalculatorUi.Input("PDF 쪽 번호", "");
            page.Children.Add(CalculatorUi.Row(CalculatorUi.Field("리비전", rev), CalculatorUi.Field("시트·행", locator)));
            page.Children.Add(CalculatorUi.Field("PDF 쪽 번호 · 선택", pdfPage));
            var pin = Ui.Button("파일 선택 후 이 판본 고정", async delegate
            {
                var picker = new OpenFileDialog { Title = "이 회의에 고정할 원본 파일 선택", CheckFileExists = true };
                if (picker.ShowDialog(this) != true) return;
                int number = 0;
                if (!String.IsNullOrWhiteSpace(pdfPage.Text) && (!Int32.TryParse(pdfPage.Text, out number) || number < 1 ||
                    !String.Equals(Path.GetExtension(picker.FileName), ".pdf", StringComparison.OrdinalIgnoreCase)))
                { status.Text = "PDF 파일의 쪽 번호를 1 이상의 정수로 입력하세요."; return; }
                filing = true; IsEnabled = false;
                try
                {
                    saveDraft();
                    var result = await archive.ImportAsync(day, new[] { picker.FileName },archive.ByWeek,false);
                    if (result.Added == 0) { status.Text = String.Join(" · ", result.Errors); return; }
                    var path = result.Paths.Single();
                    var hash = await Task.Run(() => Digest(path));
                    var pinned = new MeetingEvidence { ArchivedPath = path, FileName = Path.GetFileName(picker.FileName), Revision = rev.Text.Trim(), Location = locator.Text.Trim(),
                        PdfPage = number > 0 ? (int?)number : null, Digest = hash };
                    note.Files = (note.Files ?? new MeetingEvidence[0]).Concat(new[] { pinned }).ToArray();
                    planner.SaveMeeting(note); Render(); status.Text = "이 회의의 보관 사본을 고정했습니다.";
                }
                catch (Exception e) { status.Text = e.Message; }
                finally { filing = false; IsEnabled = true; }
            }, Ui.Raised, Ui.Accent); page.Children.Add(pin);
        }

        internal static string Digest(string path)
        {
            using (var input = File.OpenRead(path))
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "");
        }

        private async void InspectEvidence(MeetingEvidence evidence)
        {
            try
            {
                if (!File.Exists(evidence.ArchivedPath)) { status.Text = "보관 사본을 찾을 수 없습니다. " + evidence.FileName; return; }
                if (String.Equals(Path.GetExtension(evidence.ArchivedPath), ".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    new PinnedPdfWindow(evidence) { Owner = this }.Show();
                    return;
                }
                var hash = await Task.Run(() => Digest(evidence.ArchivedPath));
                status.Text = hash == evidence.Digest ? "회의 당시 판본과 일치합니다." : "보관 파일의 내용이 회의 당시와 달라졌습니다.";
                RevealPath(evidence.ArchivedPath);
            }
            catch (Exception e) { status.Text = e.Message; }
        }

        internal static void RevealPath(string path)
        {
            if (Directory.Exists(path)) { using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })) { } }
            else if (File.Exists(path)) { using (Process.Start("explorer.exe", "/select,\"" + path + "\"")) { } }
            else throw new PlannerInputException("파일 또는 폴더의 위치를 확인하세요.");
        }

        private void Crew()
        {
            Heading("현장 인원 배치");
            var date = DateField("작업일", day);
            var who = Field("담당자"); var job = Field("현장 · 작업명");
            var from = CalculatorUi.Input("시작", "09:00"); var to = CalculatorUi.Input("종료", "10:00");
            page.Children.Add(CalculatorUi.Row(CalculatorUi.Field("시작", from), CalculatorUi.Field("종료", to)));
            var times = new StackPanel(); var actions = new WrapPanel();
            Action refresh = delegate
            {
                times.Children.Clear(); if (!date.SelectedDate.HasValue) return; day = date.SelectedDate.Value;
                var assignments = planner.Events.Where(e => !String.IsNullOrWhiteSpace(e.Worker) && e.OccursOn(day)).OrderBy(e => e.Worker).ThenBy(e=>e.Start).ToArray();
                if (assignments.Length == 0) times.Children.Add(Ui.Text("이 PC에 등록된 배정이 없습니다.", 12, Ui.Dim));
                foreach (var e in assignments) times.Children.Add(Ui.Text(e.Worker + "    " + e.Start.ToString("HH:mm") + "–" + e.End.ToString("HH:mm") + "    " + e.Title, 14, Ui.Ink));
            };
            actions.Children.Add(ActionButton("배정 등록", delegate
            {
                if (!date.SelectedDate.HasValue) throw new PlannerInputException("작업일을 선택하세요.");
                planner.AssignCrew(who.Text, job.Text, date.SelectedDate.Value, from.Text, to.Text);
                refresh(); status.Text = "달력에 배정했습니다."; job.Clear();
            }, status));
            actions.Children.Add(ActionButton("다음 빈 시간", delegate
            {
                if (!date.SelectedDate.HasValue || String.IsNullOrWhiteSpace(who.Text)) throw new PlannerInputException("작업일과 담당자를 입력하세요.");
                var a = PlannerStore.ParseOptionalTime(from.Text); var b = PlannerStore.ParseOptionalTime(to.Text);
                if (!a.HasValue || !b.HasValue || a >= b) throw new PlannerInputException("시작·종료 시각을 확인하세요.");
                var duration = b.Value - a.Value;
                var next = planner.NextCrewSlot(who.Text, date.SelectedDate.Value + a.Value, duration);
                if (!next.HasValue) { status.Text = "18시 전 가능한 시간이 없습니다."; return; }
                from.Text = next.Value.ToString("HH:mm"); to.Text = (next.Value + duration).ToString("HH:mm");
                status.Text = "로컬 배정 기준 후보 · 현장 참석 확인 전";
            }, status));
            page.Children.Add(actions); Heading("당일 배정"); page.Children.Add(times);
            date.SelectedDateChanged += delegate { refresh(); }; refresh();
        }

        private void AddActionRow(PlannerTask action)
        {
            var row=new CheckBox {Content=action.Title+(String.IsNullOrEmpty(action.DueDay)?"":"   ·   "+action.DueDay+" 마감"),
                IsChecked=action.Done,Foreground=action.Done?Ui.Dim:Ui.Ink,Margin=new Thickness(2,4,0,4)};
            AutomationProperties.SetName(row,"조치 완료 · "+action.Title);
            row.Click+=delegate {Guard(delegate {planner.SetDone(action.Id,row.IsChecked==true);});};
            page.Children.Add(row);
        }

        private void Progress()
        {
            Heading("업무 진척");
            var groups=planner.WorkMeetingsFor(cloud.Events).GroupBy(m=>String.IsNullOrWhiteSpace(m.Project)?"프로젝트 미지정":m.Project.Trim(),StringComparer.CurrentCultureIgnoreCase)
                .OrderBy(g=>g.Key,StringComparer.CurrentCultureIgnoreCase).ToArray();
            if(groups.Length==0)
            {
                Hint("회의에 담당자와 확인일을 적으면 검토 상태와 후속 조치를 여기서 볼 수 있습니다.");
                page.Children.Add(ActionButton("회의 열기",delegate {section="회의·회신";meetingId=null;Render();},status));
            }
            foreach(var group in groups)
            {
                Heading(group.Key);
                var actions=group.SelectMany(m=>m.ActionIds??new string[0]).Distinct().Select(planner.Task).Where(t=>t!=null).ToArray();
                var outstanding = group.Count(MeetingReview.Pending);
                page.Children.Add(Ui.Text("조치 완료 "+actions.Count(t=>t.Done)+" / "+actions.Length+"   ·   후속 확인 "+outstanding,13,Ui.Accent,true));
                foreach(var record in group.OrderByDescending(m=>m.Day))
                {
                    var m=record;
                    var link=ActionButton(UnifiedSearch.Join(m.Day, m.Title, ReviewCaption(m)),delegate {meetingId=m.EventId;section="회의·회신";Render();},status);
                    link.HorizontalContentAlignment=HorizontalAlignment.Left;page.Children.Add(link);
                    foreach(var id in m.ActionIds??new string[0]) {var action=planner.Task(id);if(action!=null)AddActionRow(action);}
                }
            }
        }

        private void Files()
        {
            Heading("날짜별 자료 이력"); var date = DateField("기준 날짜", day);
            var list = new StackPanel(); page.Children.Add(list);
            Action refresh = delegate
            {
                list.Children.Clear(); if (!date.SelectedDate.HasValue) return; day = date.SelectedDate.Value;
                foreach (var path in new[] { archive.DayPath(day), archive.WeekPath(day) })
                {
                    list.Children.Add(Ui.Text(Path.GetFileName(path), 15, Ui.Accent, true));
                    if (!Directory.Exists(path)) { list.Children.Add(Ui.Text("보관된 자료 없음", 12, Ui.Dim)); continue; }
                    list.Children.Add(ActionButton("탐색기에서 폴더 열기", () => RevealPath(path), status));
                    foreach (var f in Directory.EnumerateFileSystemEntries(path).OrderBy(Path.GetFileName, StringComparer.CurrentCultureIgnoreCase))
                    {
                        var file = f;
                        var row = ActionButton(Path.GetFileName(file), () => RevealPath(file), status);
                        row.HorizontalContentAlignment = HorizontalAlignment.Left; list.Children.Add(row);
                    }
                }
            };
            date.SelectedDateChanged += delegate { Guard(refresh); }; Guard(refresh);
        }

        private void Guard(Action action)
        {
            try { action(); } catch (IOException e) { status.Text = e.Message; } catch (UnauthorizedAccessException e) { status.Text = e.Message; }
        }

    }
}
