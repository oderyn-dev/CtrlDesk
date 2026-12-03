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
            foreach(var provider in new[]{QueryMode.Google}.Concat(AiProviders.Choices))
            {
                var chosen=provider;
                var label=chosen==QueryMode.Google?"Google 검색":chosen+"에 질문";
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
        private readonly ComboBox picker;
        internal void FocusProvider(QueryMode mode)
        {
            var index=Array.IndexOf(AiProviders.Choices,mode);if(index>=0)picker.SelectedIndex=index;
        }
        internal AiSettingsWindow(AiAssistant service, QueryMode initial)
        {
            Title="CtrlDesk · AI 연결"; Width=Math.Min(475,SystemParameters.WorkArea.Width);
            Height=Math.Min(510,SystemParameters.WorkArea.Height); Background=Ui.Surface; FontFamily=Ui.Typeface;
            WindowStartupLocation=WindowStartupLocation.CenterScreen; Ui.UseSoftwareRendering(this);
            FormControls.StyleScrolling(this);
            var frame=new DockPanel { Margin=new Thickness(20,16,20,14) };
            var page=new StackPanel();
            page.Children.Add(Ui.Text("AI 연결",22,Ui.Ink,true));
            var provider=CalculatorUi.Choice("AI 서비스",Math.Max(0,Array.IndexOf(AiProviders.Choices,initial)),"Claude","GPT · OpenAI","Gemini · Google","Ollama");
            page.Children.Add(CalculatorUi.Field("서비스",provider));
            picker=provider;
            var fields=new ContentControl(); page.Children.Add(fields);
            var status=CalculatorUi.Paragraph(service.SettingsProblem??"",12,Ui.Warning);
            var panes=new StackPanel[AiProviders.Choices.Length];
            var models=new ComboBox[panes.Length]; var keys=new PasswordBox[panes.Length]; var previews=new CheckBox[panes.Length];
            var workspace=CalculatorUi.Input("Claude 워크스페이스 ID",service.Options.Workspace??"");
            var cancel=new CancellationTokenSource();
            var starting=service.Options.Copy();
            for(int i=0;i<panes.Length;i++)
            {
                var mode=AiProviders.Choices[i]; var form=panes[i]=new StackPanel(); var savedKey=AiProviders.Key(starting,mode);
                if(mode!=QueryMode.Ollama)
                {
                    var key=keys[i]=new PasswordBox{Height=31,Background=Ui.Raised,Foreground=Ui.Ink,CaretBrush=Ui.Ink,Padding=new Thickness(6,3,6,3),MaxLength=1024};
                    AutomationProperties.SetName(key,mode+" API 키");
                    form.Children.Add(CalculatorUi.Field(String.IsNullOrEmpty(savedKey)?"API 키":"API 키 · 저장됨 (교체할 때 입력)",key));
                }
                var model=models[i]=CalculatorUi.EditableChoice(mode+" 모델 ID");
                if(mode==QueryMode.Claude)model.ItemsSource=AiOptions.SuggestedModels;
                model.Text=starting.Model(mode)??"";
                AutomationProperties.SetName(model,mode+" 모델 ID"); form.Children.Add(CalculatorUi.Field("모델 ID",model));
                if(mode==QueryMode.Claude)form.Children.Add(CalculatorUi.Field("워크스페이스 ID · 선택",workspace));
                if(mode==QueryMode.Ollama)
                {
                    var route=CalculatorUi.Paragraph("",12,Ui.Dim);
                    Action<string> showRoute=delegate(string name) {
                        route.Text=String.IsNullOrWhiteSpace(name) ? "이 PC의 Ollama에 연결합니다. 클라우드 모델은 원격에서 실행됩니다." :
                            service.OllamaRoute(name) + " · 이 PC의 Ollama를 통해 연결";
                    };
                    showRoute(model.Text);
                    model.AddHandler(TextBox.TextChangedEvent,new TextChangedEventHandler(delegate(object sender, TextChangedEventArgs e) {
                        var input=e.OriginalSource as TextBox;
                        if(input!=null)showRoute(input.Text);
                    }));
                    var list=Ui.Button("Ollama 모델 목록 불러오기",async delegate {
                        try {var names=await service.InstalledModels(cancel.Token);if(cancel.IsCancellationRequested)return;
                            var previous=model.Text;model.ItemsSource=names;model.Text=names.Contains(previous)?previous:names.FirstOrDefault()??"";
                            showRoute(model.Text); status.Text=names.Length==0?"모델 목록이 비어 있어요.":"";}
                        catch(Exception){if(!cancel.IsCancellationRequested)status.Text="이 PC에서 Ollama를 실행하고 다시 시도하세요.";}
                    },Ui.Raised); form.Children.Add(list);
                    form.Children.Add(route);
                }
                var check=previews[i]=new CheckBox{Content="일반 질문을 보내기 전에 확인",IsChecked=!starting.SkipPreview(mode),Foreground=Ui.Ink,Margin=new Thickness(0,12,0,8)};
                form.Children.Add(check);
                if (mode != QueryMode.Ollama)
                {
                    var url=mode==QueryMode.GPT?"https://platform.openai.com/api-keys":mode==QueryMode.Gemini?"https://aistudio.google.com/apikey":"https://platform.claude.com/settings/keys";
                    form.Children.Add(Ui.Button(AiProviders.Destination(mode)+" API 키 관리 ↗",delegate {
                        try{DesktopLink.Open(new Uri(url));}catch(PlannerInputException ex){status.Text=ex.Message;}
                    },null,Ui.Accent));
                }
            }
            Action change=delegate {fields.Content=panes[provider.SelectedIndex]; status.Text=service.SettingsProblem??"";};
            provider.SelectionChanged+=delegate {change();};change();

            var save=Ui.Button("연결 정보 저장",delegate {
                var selected=AiProviders.Choices[provider.SelectedIndex];var next=service.Options.Copy();
                for(int i=0;i<panes.Length;i++)
                {
                    var mode=AiProviders.Choices[i];
                    var model=models[i].Text.Trim(); var key=keys[i]==null?null:keys[i].Password.Trim();
                    if(mode!=selected && model==(starting.Model(mode)??"") && String.IsNullOrEmpty(key) &&
                        (previews[i]==null || (previews[i].IsChecked!=true)==starting.SkipPreview(mode)) &&
                        (mode!=QueryMode.Claude || workspace.Text==(starting.Workspace??"")))continue;
                    if(String.IsNullOrEmpty(key))key=AiProviders.Key(next,mode);
                    if(model.Length==0 || model.Length>180 || model.Any(Char.IsControl) || (mode!=QueryMode.Ollama && String.IsNullOrWhiteSpace(key)))
                    {provider.SelectedIndex=i;status.Text=mode+" 모델 ID"+(mode==QueryMode.Ollama?"":"와 API 키")+"를 입력하세요.";return;}
                    if((key??"").Any(c=>Char.IsControl(c)||Char.IsWhiteSpace(c)) ||
                        (mode==QueryMode.Claude && workspace.Text.Trim().Any(c=>Char.IsControl(c)||Char.IsWhiteSpace(c))))
                    {provider.SelectedIndex=i;status.Text="키와 워크스페이스 ID의 공백을 확인하세요.";return;}
                    if(mode==QueryMode.Gemini) {try{AiProviders.Endpoint(mode,model);}catch(PlannerInputException ex){provider.SelectedIndex=i;status.Text=ex.Message;return;}}
                    switch(mode) {
                        case QueryMode.Claude: next.ClaudeKey=key;next.ClaudeModel=model;next.Workspace=workspace.Text.Trim();next.ModelChosen=model!=AiOptions.DefaultModel;break;
                        case QueryMode.GPT: next.OpenAIKey=key;next.OpenAIModel=model;break;
                        case QueryMode.Gemini: next.GeminiKey=key;next.GeminiModel=model;break;
                        case QueryMode.Ollama: next.LocalModel=model;break;
                    }
                    if(previews[i]!=null)next.SetSkipPreview(mode,previews[i].IsChecked!=true);
                }
                try {next.PreferredService=selected.ToString();service.Save(next);service.Select(selected);Close();}
                catch(PlannerInputException e){status.Text=e.Message;}
            },Ui.Accent,Ui.AccentInk);
            var footer=new DockPanel {LastChildFill=true,Margin=new Thickness(0,10,0,0)};
            save.Padding=new Thickness(14,7,14,7);DockPanel.SetDock(save,Dock.Right);footer.Children.Add(save);footer.Children.Add(status);
            DockPanel.SetDock(footer,Dock.Bottom);frame.Children.Add(footer);
            frame.Children.Add(new ScrollViewer {Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            Content=frame;
            Closed+=delegate {cancel.Cancel();foreach(var k in keys)if(k!=null)k.Clear();cancel.Dispose();};
        }
    }
}
