using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace CtrlDesk
{
    internal sealed class FieldTools : StackPanel
    {
        private readonly PlannerStore planner;
        private readonly Action<FeederScenario> fullCalculator;
        private readonly Expander tools=new Expander {Header="전장 퀵 도구",Foreground=Ui.Accent,FontSize=12};
        private readonly StackPanel body=new StackPanel();
        internal FieldTools(PlannerStore store,Action<FeederScenario> open,DesktopPreferences prefs=null)
        {
            planner=store;
            fullCalculator=open;
            Margin=new Thickness(0,8,0,5);
            Children.Add(tools);
            tools.Expanded+=delegate {if(tools.Content==null)Build();};
        }
        private void Build()
        {
            var which=CalculatorUi.Choice("전장 퀵 도구 선택",0,"부하 · 배선","AWG ↔ SQ","오늘 체크리스트");
            body.Children.Add(which);
            var views=new FrameworkElement[]{Quick(),Gauge(),Checklist()};
            foreach(var v in views)body.Children.Add(v);
            Action show=delegate{for(int i=0;i<views.Length;i++)views[i].Visibility=i==which.SelectedIndex?Visibility.Visible:Visibility.Collapsed;};
            which.SelectionChanged+=delegate{show();};
            show();
            tools.Content=body;
        }
        private static StackPanel Pane(){return new StackPanel {Margin=new Thickness(0,7,0,0)};}
        private static void Report(TextBlock label,Action action)
        {
            try {action();}catch(PlannerInputException e){label.Text=e.Message;}
            catch(System.IO.IOException){label.Text="로컬 파일에 저장하지 못했습니다.";}
            catch(UnauthorizedAccessException){label.Text="저장 경로의 쓰기 권한을 확인하세요.";}
            catch(OverflowException){label.Text="입력 숫자가 계산 범위를 벗어났습니다.";}
        }
        private FrameworkElement Quick()
        {
            var p=Pane();
            var sys=CalculatorUi.Choice("퀵 계통",0,"3상 380 V","3상 220 V","단상 220 V","DC 24 V");
            var basis=CalculatorUi.Choice("퀵 용량 단위",0,"kW","kVA");
            p.Children.Add(DesignUi.Columns(sys,basis,5));
            var rating=DesignUi.Box("퀵 부하 용량","10");
            var length=DesignUi.Box("퀵 편도 길이","10");
            p.Children.Add(DesignUi.Columns(CalculatorUi.Field("용량",rating),CalculatorUi.Field("편도 m",length),5));
            var pf=DesignUi.Box("퀵 역률","0.85");
            var demand=DesignUi.Box("퀵 수용률","80");
            var div=DesignUi.Box("퀵 부등률","1.20");
            var safe=DesignUi.Box("퀵 안전율","1.25");
            var lim=DesignUi.Box("퀵 허용 강하율","3");
            var conditions=Pane();
            conditions.Children.Add(DesignUi.Columns(CalculatorUi.Field("역률",pf),CalculatorUi.Field("수용 %",demand),5));
            conditions.Children.Add(DesignUi.Columns(CalculatorUi.Field("부등률",div),CalculatorUi.Field("안전율",safe),5));
            conditions.Children.Add(CalculatorUi.Field("허용 강하 (%)",lim));
            p.Children.Add(new Expander {Header="계산 조건",Content=conditions,Foreground=Ui.Dim,Margin=new Thickness(0,5,0,4)});
            var result=DesignUi.Hint("");
            result.Foreground=Ui.Ink;
            p.Children.Add(result);
            FeederScenario scenario=null;
            string summary="";
            var copy=DesignUi.Action("복사",delegate{Copy(summary,result);});
            var full=DesignUi.Action("상세 계산",delegate {if(scenario!=null)fullCalculator(scenario);});
            var actions=DesignUi.Columns(copy,full,5);
            actions.Margin=new Thickness(0,5,0,0);
            p.Children.Add(actions);
            Action calculate=delegate {
                scenario=null;
                summary="";
                copy.IsEnabled=full.IsEnabled=false;
                Report(result,delegate{
                    bool dc=sys.SelectedIndex==3;pf.IsEnabled=basis.IsEnabled=!dc;
                    var values=new FeederScenario {Supply=sys.SelectedIndex,Apparent=!dc&&basis.SelectedIndex==1,Rating=DesignUi.Read(rating),
                        Pf=dc?1:DesignUi.Read(pf),Demand=DesignUi.Read(demand),Diversity=DesignUi.Read(div),Safety=DesignUi.Read(safe),
                        Length=DesignUi.Read(length),DropLimit=DesignUi.Read(lim)};
                    var r=values.Calculate();if(r.DesignAmps==0)throw new PlannerInputException("부하와 수용률을 입력하세요.");
                    var inp=new DropInputs{Cable=dc?DropCable.Hookup:DropCable.Metric,Circuit=r.Phase,Volts=r.Volts,
                        Amps=r.DesignAmps,ProtectionAmps=r.Breaker==null?0:r.Trip,Length=values.Length,Limit=values.DropLimit,
                        PowerFactor=r.PowerFactor,Reactance=.08m,ConductorTemp=70,Route=CableRoute.B2,Ambient=dc?30:40,Derating=1};
                    var wire=VoltageDrop.Check(inp,inp.Options(),-1).Choice;
                    var first=DesignUi.F(r.DesignAmps,"0.##")+" A  ·  "+(r.Breaker!=null?r.Trip+" AT":dc?"DC 보호기 별도":"차단기 표 초과");
                    var line=wire==null?"케이블 표 범위 초과":wire.Wire.Size+" · "+wire.Wire.AlternateSize+"\n강하 "+DesignUi.F(wire.Percent,"0.###")+"%";
                    var assumption=dc?"UL 1015 · 주위 30 °C":"IEC B2 · 주위 40 °C";
                    result.Text=first+"\n"+line; result.ToolTip=assumption+" · 도체 70 °C · 강하 한도 "+values.DropLimit+"% · 단락전류 미검토";
                    summary=LoadDashboard.CircuitName(r.Phase)+" "+r.Volts+" V · 편도 "+values.Length+" m\r\n"+result.Text+"\r\n"+result.ToolTip;
                    scenario=values;copy.IsEnabled=full.IsEnabled=true;
                });
            };
            foreach(var b in new[]{rating,length,pf,demand,div,safe,lim})b.TextChanged+=delegate{calculate();};
            sys.SelectionChanged+=delegate{calculate();};
            basis.SelectionChanged+=delegate{calculate();};
            calculate();
            return p;
        }
        private static void Copy(string text,TextBlock feedback)
        {if(String.IsNullOrEmpty(text))return;try{Clipboard.SetText(text);feedback.ToolTip="클립보드에 복사했습니다.";}
            catch(System.Runtime.InteropServices.ExternalException){feedback.Text="클립보드가 사용 중입니다.";}}
        private FrameworkElement Gauge()
        {
            var p=Pane();
            var unit=CalculatorUi.Choice("퀵 변환 방향",0,"AWG → SQ","SQ → AWG");
            var input=DesignUi.Box("퀵 전선 규격","16");
            var answer=DesignUi.Hint("");
            p.Children.Add(unit);
            p.Children.Add(input);
            p.Children.Add(answer);
            string value="";
            var copy=DesignUi.Action("변환값 복사",delegate{Copy(value,answer);});
            p.Children.Add(copy);
            Action update=delegate{value="";copy.IsEnabled=false;Report(answer,delegate{
                if(unit.SelectedIndex==0){int g=WireGauge.ParseGauge(input.Text);value=WireGauge.GaugeLabel(g)+" ≈ "+WireGauge.AreaLabel(g)+" SQ";}
                else {var area=DesignUi.Read(input);value=DesignUi.F(area,"0.####")+" SQ · "+WireGauge.GaugeRange(area);}
                answer.Text=value;copy.IsEnabled=true;});};
            input.TextChanged+=delegate{update();};
            unit.SelectionChanged+=delegate{update();};
            update();
            return p;
        }
        private FrameworkElement Checklist()
        {
            var p=Pane();
            var group=CalculatorUi.Choice("점검 목록",0,"도면 출도 전","현장 검수 전");
            p.Children.Add(group);
            var preview=DesignUi.Hint("");
            p.Children.Add(preview);
            Action show=delegate{preview.Text=String.Join("\n",FieldPlan.Checks[group.SelectedIndex]);};
            group.SelectionChanged+=delegate{show();};
            show();
            p.Children.Add(DesignUi.Action("오늘 할 일에 추가",delegate{Report(preview,delegate{planner.ApplyFieldTasks(FieldPlan.Checklist(group.SelectedIndex,DateTime.Today));
                preview.Text="오늘 할 일에서 항목별로 완료할 수 있습니다.";});}));return p;
        }
    }
}
