using System;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WorkCalendar
{
    internal sealed class QueryBar : DockPanel
    {
        private readonly AiAssistant ai;
        private readonly Button mode;
        private readonly InlineEntry input;
        private readonly Action<string> local;
        private bool searchLocal;
        internal QueryBar(AiAssistant ai, Action<string> local = null)
        {
            this.ai=ai;
            this.local=local;
            mode=Ui.Button("Google ▾",delegate { Choose(); },null,Ui.Accent);
            mode.FontSize=11; mode.Padding=new Thickness(3,1,4,1); mode.ToolTip="검색 서비스 선택";
            AutomationProperties.SetName(mode,"검색 서비스 선택");
            DockPanel.SetDock(mode,Dock.Left); Children.Add(mode);
            input=new InlineEntry("Google 검색","검색어 입력  ↵","",31,query=>
            {
                if(searchLocal && local!=null) local(query);
                else if(ai==null || ai.Mode==QueryMode.Google) DesktopLink.Open(DesktopLink.GoogleQuery(query));
                else ai.Ask(ai.Mode,query);
            },help:"Enter로 Google 검색");
            Children.Add(input);
            if(ai!=null)
            {
                Loaded+=delegate { ai.ModeChanged+=OnMode; OnMode(null,EventArgs.Empty); };
                Unloaded+=delegate { ai.ModeChanged-=OnMode; };
            }
        }
        private void OnMode(object sender,EventArgs e)
        {
            if(searchLocal){mode.Content="내 업무 ▾";input.SetPrompt("내 업무 검색","설비코드·일정 검색","내 일정, 할 일, 자료 및 회신에서 찾습니다.");return;}
            var name=ai.Mode.ToString();
            mode.Content=name+" ▾";
            var web=ai.Mode==QueryMode.Google;
            input.SetPrompt(web?"Google 검색":name+" 질문",web?"검색어 입력  ↵":"질문 입력  ↵","Enter로 "+name+(web?" 검색":"에 질문"));
        }
        private void Choose()
        {
            var menu=Ui.Menu();
            if(local!=null)menu.Items.Add(Ui.MenuAction("내 업무 통합 검색",delegate {searchLocal=true;OnMode(null,EventArgs.Empty);input.Begin();}));
            foreach(var provider in new[]{QueryMode.Google,QueryMode.Claude,QueryMode.Ollama})
            {
                var chosen=provider;
                var label=chosen==QueryMode.Google?"Google 검색":chosen==QueryMode.Claude?"Claude에 질문":"Ollama에 질문 · 이 PC";
                if (ai!=null) menu.Items.Add(Ui.MenuAction(label,delegate {searchLocal=false;ai.Select(chosen);input.Begin();}));
            }
            menu.Items.Add(new Separator());
            if(ai!=null){menu.Items.Add(Ui.MenuAction("AI 비서 창 열기",delegate {ai.OpenAssistant();}));
            menu.Items.Add(Ui.MenuAction("AI 연결 설정…",delegate {ai.OpenSettings();}));}
            menu.PlacementTarget=mode;menu.Placement=PlacementMode.Bottom;menu.IsOpen=true;
        }
    }

    internal sealed class AiSettingsWindow : Window
    {
        internal AiSettingsWindow(AiAssistant service,bool local)
        {
            Title="CtrlDesk · AI 연결"; Width=Math.Min(440,SystemParameters.WorkArea.Width);
            Height=Math.Min(480,SystemParameters.WorkArea.Height);Background=Ui.Surface;FontFamily=Ui.Typeface;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;Ui.UseSoftwareRendering(this);
            var page=new StackPanel {Margin=new Thickness(18)};
            var provider=CalculatorUi.Choice("AI 서비스",local?1:0,"Claude API","Ollama · 이 PC");
            page.Children.Add(CalculatorUi.Field("AI 서비스",provider));
            var cloud=new StackPanel();var machine=new StackPanel();
            cloud.Children.Add(CalculatorUi.Paragraph("Claude Console에서 만든 키와 사용 가능한 모델 ID를 입력하세요.",12,Ui.Dim));
            var key=new PasswordBox{Height=30,Background=Ui.Raised,Foreground=Ui.Ink,CaretBrush=Ui.Ink,Padding=new Thickness(6,3,6,3),MaxLength=1024};
            AutomationProperties.SetName(key,"Claude API 키");
            cloud.Children.Add(CalculatorUi.Field(String.IsNullOrEmpty(service.Options.ClaudeKey)?"API 키":"API 키 · 변경할 때만 입력",key));
            var model=new ComboBox{IsEditable=true,Text=service.Options.ClaudeModel??AiOptions.DefaultModel,Height=30,ItemsSource=AiOptions.SuggestedModels};
            AutomationProperties.SetName(model,"Claude 모델 ID");
            cloud.Children.Add(CalculatorUi.Field("모델 ID · 기본 "+AiOptions.DefaultModel,model));
            var workspace=CalculatorUi.Input("Claude 워크스페이스 ID",service.Options.Workspace??"");
            cloud.Children.Add(CalculatorUi.Field("워크스페이스 ID · 조직 키 사용 시",workspace));
            var confirm=new CheckBox{Content="보내기 전에 전송 내용 확인",IsChecked=!service.Options.SendWithoutPreview,Foreground=Ui.Ink,FontSize=12,Margin=new Thickness(0,2,0,8)};
            AutomationProperties.SetName(confirm,"보내기 전에 전송 내용 확인");
            cloud.Children.Add(confirm);
            var status=CalculatorUi.Paragraph(service.SettingsProblem??"",12,Ui.Warning);
            var open=Ui.Button("Claude 키 발급 페이지 ↗",delegate
            {
                try { DesktopLink.Open(new Uri("https://platform.claude.com/settings/keys")); }
                catch(PlannerInputException e) { status.Text=e.Message; }
            },null,Ui.Accent);
            cloud.Children.Add(open);
            var localModel=new ComboBox{IsEditable=true,Text=service.Options.LocalModel??"",Height=30};
            AutomationProperties.SetName(localModel,"설치된 Ollama 모델");
            machine.Children.Add(CalculatorUi.Paragraph("이 PC에서 Ollama를 실행한 뒤 설치된 모델을 선택하세요.",12,Ui.Dim));
            machine.Children.Add(CalculatorUi.Field("로컬 모델",localModel));
            var cancel=new CancellationTokenSource();
            var list=Ui.Button("설치된 모델 불러오기",async delegate
            {
                try
                {
                    var names=await service.InstalledModels(cancel.Token);
                    if(cancel.IsCancellationRequested)return;
                    var previous=localModel.Text;
                    localModel.ItemsSource=names;
                    localModel.Text=names.Contains(previous)?previous:names.FirstOrDefault()??"";
                    status.Text=names.Length==0?"설치된 모델이 없어요. Ollama에서 모델을 먼저 추가하세요.":"";
                }
                catch(Exception e){if(!cancel.IsCancellationRequested)status.Text=e is PlannerInputException?e.Message:"이 PC에서 Ollama를 실행한 뒤 다시 시도하세요.";}
            },Ui.Raised);
            machine.Children.Add(list);
            page.Children.Add(cloud);page.Children.Add(machine);page.Children.Add(status);
            Action change=delegate {cloud.Visibility=provider.SelectedIndex==0?Visibility.Visible:Visibility.Collapsed;
                machine.Visibility=provider.SelectedIndex==1?Visibility.Visible:Visibility.Collapsed;};
            provider.SelectionChanged+=delegate {change();};change();
            var save=Ui.Button("연결 정보 저장",delegate
            {
                var next=service.Options.Copy();
                if(provider.SelectedIndex==0)
                {
                    if(!String.IsNullOrWhiteSpace(key.Password))next.ClaudeKey=key.Password.Trim();
                    next.ClaudeModel=model.Text.Trim();next.Workspace=workspace.Text.Trim();
                    next.ModelChosen=next.ClaudeModel!=AiOptions.DefaultModel;next.SendWithoutPreview=confirm.IsChecked!=true;
                    if(String.IsNullOrEmpty(next.ClaudeKey)||String.IsNullOrEmpty(next.ClaudeModel)){status.Text="API 키와 모델 ID를 입력하세요.";return;}
                    if(next.ClaudeKey.Any(Char.IsWhiteSpace)||next.ClaudeKey.Any(Char.IsControl)||
                        next.Workspace.Any(Char.IsWhiteSpace)||next.Workspace.Any(Char.IsControl)){status.Text="키와 워크스페이스 ID의 공백을 확인하세요.";return;}
                }
                else
                {
                    next.LocalModel=localModel.Text.Trim();
                    if(String.IsNullOrEmpty(next.LocalModel)){status.Text="Ollama에 설치한 모델 이름을 입력하세요.";return;}
                }
                try{service.Save(next);service.Select(provider.SelectedIndex==0?QueryMode.Claude:QueryMode.Ollama);Close();}
                catch(PlannerInputException e){status.Text=e.Message;}
            },Ui.Accent,Ui.AccentInk);
            save.Margin=new Thickness(0,8,0,0);page.Children.Add(save);
            Content=new ScrollViewer {Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            Closed+=delegate {cancel.Cancel();key.Clear();cancel.Dispose();};
        }
    }

}
