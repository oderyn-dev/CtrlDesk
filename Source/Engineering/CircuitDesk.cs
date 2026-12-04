using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class CircuitDesk : StackPanel
    {
        private readonly ChoiceStrip pages = new ChoiceStrip(0,"A · W · V 환산","모터 → 서보","24 V · CP","메인 MCCB");
        private readonly ContentControl content = new ContentControl();
        internal CircuitDesk(Action<Circuit,decimal,decimal,decimal,decimal?> cable, string worksheetPath)
        {
            Children.Add(DesignUi.Title("회로 전류"));
            pages.Margin=new Thickness(0,10,0,12);
            Children.Add(pages);
            Children.Add(content);
            var main=new MainCircuitPanel(cable);
            Action<decimal,string,decimal,decimal?> toMain=delegate(decimal amps,string origin,decimal volts,decimal? pf) {
                main.FromBranch(amps,origin,volts,pf);
                pages.Selected=3;
            };
            var servo=new ServoCircuitPanel(toMain);
            var dc=new DcBranchPanel(worksheetPath);
            Action<int> drawing=delegate(int page) {
                if(page==1)servo.SelectFirstMotor();
                else if(page==2)dc.SelectSupply();
                else main.Example();
                pages.Selected=page;
            };
            var panels=new UIElement[] {new CircuitConvertPanel(cable,toMain,drawing),servo,dc,main};
            pages.Changed+=delegate {content.Content=panels[pages.Selected];};
            content.Content=panels[0];
        }

        internal static Border Section(string title, StackPanel body, UIElement action=null)
        {
            body.Children.Insert(0,DesignUi.Heading(title,action));
            var card=DesignUi.Card(body);
            card.Margin=new Thickness(0,0,0,10);
            return card;
        }
        internal static Grid Row(UIElement a, UIElement b)
        { var row=DesignUi.Columns(a,b,14); row.Margin=new Thickness(0,9,0,0); return row; }
        internal static Border Result(TextBlock label, TextBlock value, TextBlock detail)
        {
            label.Foreground=DesignUi.Mint;
            value.FontSize=32;
            value.FontWeight=FontWeights.SemiBold;
            value.Foreground=DesignUi.Paper;
            value.Margin=new Thickness(0,2,0,4);
            value.TextWrapping=TextWrapping.Wrap;
            var s=new StackPanel();
            s.Children.Add(label);
            s.Children.Add(value);
            s.Children.Add(detail);
            var card=DesignUi.Card(s,16);
            card.Background=DesignUi.BluePanel;
            card.Margin=new Thickness(0,0,0,10);
            return card;
        }
        internal static decimal? Optional(TextBox box) {return String.IsNullOrWhiteSpace(box.Text)?(decimal?)null:DesignUi.Read(box);}
        internal static string A(decimal n) {return DesignUi.F(n,"0.####")+" A";}
        internal static string InputNumber(decimal n) {return n.ToString("0.############################",CultureInfo.InvariantCulture);}
        internal static void Error(TextBlock value, TextBlock detail, string message)
        { value.Text="—"; detail.Text=message; detail.Foreground=Ui.Warning; }
        internal static Button Link(string label,string url)
        {
            var link=Ui.Button(label,delegate(object sender,RoutedEventArgs args) {
                try {DesktopLink.Open(new Uri(url));}
                catch (PlannerInputException ex) { ((Button)sender).ToolTip=ex.Message; }
            },null,DesignUi.Blue);
            link.HorizontalAlignment=HorizontalAlignment.Left;
            return link;
        }
    }

    internal sealed class CircuitConvertPanel : StackPanel
    {
        private readonly ChoiceStrip target=new ChoiceStrip(0,"전류 A","전력 W / VA","전압 V");
        private readonly ChoiceStrip phase=new ChoiceStrip(0,"직류","단상 AC","3상 AC");
        private readonly ComboBox unit=CalculatorUi.Choice("전력 단위",0,"W","kW","VA","kVA");
        private readonly TextBox volts=DesignUi.Box("회로 전압","24"), amps=DesignUi.Box("선전류",""),
            power=DesignUi.Box("전력값","12"), pf=DesignUi.Box("실제 역률","");
        private readonly TextBlock label=DesignUi.Hint(""), value=DesignUi.Hint(""), detail=DesignUi.Hint(""),
            formula=DesignUi.Hint(""), powerLabel,pfLabel=DesignUi.Hint("역률 PF");
        private readonly StackPanel voltsField, ampsField, powerField, pfField;
        private readonly WrapPanel examples=new WrapPanel();
        private readonly Button toCable,toMain;
        private CircuitReading current;
        private decimal? currentPf;
        private bool filling;

        internal CircuitConvertPanel(Action<Circuit,decimal,decimal,decimal,decimal?> cable, Action<decimal,string,decimal,decimal?> main, Action<int> drawing)
        {
            AutomationProperties.SetName(value,"환산 결과");
            Children.Add(CircuitDesk.Result(label,value,detail));
            var form=new StackPanel();
            form.Children.Add(CircuitDesk.Row(CalculatorUi.Field("구할 값",target),CalculatorUi.Field("전원",phase)));
            voltsField=CalculatorUi.Field("전압 (V · 3상은 선간)",volts);
            ampsField=CalculatorUi.Field("전류 (A · 3상은 선전류)",amps);
            powerField=CalculatorUi.Field("전력",power);
            powerLabel=(TextBlock)powerField.Children[0];
            pfField=new StackPanel();
            pfLabel.Margin=new Thickness(0,0,0,4);
            pfField.Children.Add(pfLabel);
            pfField.Children.Add(pf);
            var inputs=new Grid {Margin=new Thickness(0,10,0,0)};
            for(int i=0;i<3;i++) inputs.ColumnDefinitions.Add(new ColumnDefinition());
            foreach(var f in new[]{voltsField,ampsField,powerField}) {f.Margin=new Thickness(0,0,10,0);inputs.Children.Add(f);}
            var units=CalculatorUi.Field("전력 단위",unit);
            Grid.SetColumn(units,2);
            inputs.Children.Add(units);
            form.Children.Add(inputs);
            form.Children.Add(CircuitDesk.Row(pfField,formula));
            Children.Add(CircuitDesk.Section("전원과 명판값",form));
            examples.Children.Add(DesignUi.Action("24 V DC 연습",delegate {Example(false);}));
            var incoming=DesignUi.Action("3상 AC 연습",delegate {Example(true);});
            incoming.Margin=new Thickness(6,0,0,0);
            examples.Children.Add(incoming);
            var source=new StackPanel();
            examples.Margin=new Thickness(0,8,0,0);
            source.Children.Add(examples);
            var tree=new StackPanel {Margin=new Thickness(0,10,0,0)};
            var trunk=DesignUi.Action("인입 전류 → 메인 차단기",delegate {drawing(3);});
            trunk.HorizontalAlignment=HorizontalAlignment.Left;
            tree.Children.Add(trunk);
            foreach(var branch in new[]{"서보 부하 → 제조사 정격표","24 V 전원 → 분기 전류"})
            {
                int page=tree.Children.Count;
                var b=Ui.Button(branch,delegate {drawing(page);},null,DesignUi.Blue);
                b.HorizontalAlignment=HorizontalAlignment.Left;
                b.Padding=new Thickness(4,3,5,3);
                tree.Children.Add(b);
            }
            var treeHeader=DesignUi.Hint("계산할 회로 선택");
            treeHeader.Margin=new Thickness(0,12,0,0);
            source.Children.Add(treeHeader);
            source.Children.Add(tree);
            Children.Add(CircuitDesk.Section("회로별 계산",source));
            var actions=new WrapPanel();
            toCable=DesignUi.Action("전압강하 검증",delegate {if(current!=null && currentPf.HasValue) cable((Circuit)phase.Selected,current.Volts,current.Amps,currentPf.Value,null);});
            toMain=DesignUi.Action("메인 회로로 가져가기",delegate {if(current!=null) main(current.Amps,"환산한 3상 회로",current.Volts,currentPf);});
            toMain.Margin=new Thickness(7,0,0,0);
            actions.Children.Add(toCable);
            actions.Children.Add(toMain);
            Children.Add(actions);
            target.Changed+=ChangeTarget;
            phase.Changed+=Refresh;
            unit.SelectionChanged+=delegate {ChangeUnit();};
            foreach(var box in new[]{volts,amps,power,pf}) box.TextChanged+=delegate {Refresh();};
            Refresh();
        }
        private void ChangeTarget()
        {
            if(filling)return;
            if(current!=null)
            {
                // Keep the same operating point when solving the inverse question.
                filling=true;
                try {
                    volts.Text=CircuitDesk.InputNumber(current.Volts);
                    amps.Text=CircuitDesk.InputNumber(current.Amps);
                    power.Text=CircuitDesk.InputNumber(current.Power((CircuitUnit)unit.SelectedIndex));
                }finally{filling=false;}
            }
            Refresh();
        }
        private void ChangeUnit()
        {
            if(filling)return;
            if(current!=null && target.Selected!=(int)CircuitTarget.Power)
            {
                filling=true;
                try {
                    var units=(CircuitUnit)unit.SelectedIndex;
                    power.Text=((units==CircuitUnit.W || units==CircuitUnit.KW) && !current.Watts.HasValue)
                        ? "" : CircuitDesk.InputNumber(current.Power(units));
                }finally{filling=false;}
            }
            Refresh();
        }
        private void Example(bool incoming)
        {
            filling=true;
            try
            {
                phase.Selected=incoming?2:0;
                target.Selected=incoming?1:0;
                unit.SelectedIndex=incoming?3:0;
                volts.Text=incoming?"380":"24";
                amps.Text=incoming?"20":"";
                power.Text=incoming?"":"12";
                pf.Text="";
            }
            finally {filling=false;} Refresh();
        }
        private void Refresh()
        {
            if(filling)return;
            var which=(CircuitTarget)target.Selected;
            var kind=(Circuit)phase.Selected;
            var units=(CircuitUnit)unit.SelectedIndex;
            bool dc=kind==Circuit.Dc;
            toMain.Visibility=kind==Circuit.ThreePhase?Visibility.Visible:Visibility.Collapsed;
            var visible=new[]{voltsField,ampsField,powerField}.Where((e,i)=>i!=(which==CircuitTarget.Volts?0:which==CircuitTarget.Amps?1:2)).ToArray();
            foreach(var f in new[]{voltsField,ampsField,powerField}) f.Visibility=Visibility.Collapsed;
            for(int i=0;i<visible.Length;i++){visible[i].Visibility=Visibility.Visible;Grid.SetColumn(visible[i],i);}
            powerLabel.Text="입력 전력 ("+unit.SelectedItem+")";
            pfField.Visibility=dc?Visibility.Collapsed:Visibility.Visible;
            pfLabel.Text=(units==CircuitUnit.W || units==CircuitUnit.KW)?"실제 역률 PF":"역률 PF · W도 보려면 입력";
            formula.Text=dc?"P = V × I":kind==Circuit.SinglePhase?"S = V × I    ·    P = S × PF":"S = √3 × 선간 V × 선전류 A    ·    P = S × PF";
            label.Text=which==CircuitTarget.Amps?"부하 전류":which==CircuitTarget.Volts?"계산 전압":
                (units==CircuitUnit.W || units==CircuitUnit.KW?"유효전력":"피상전력");
            current=null;
            currentPf=null;
            toCable.IsEnabled=false;
            toMain.IsEnabled=false;
            try
            {
                currentPf=dc?(decimal?)1:CircuitDesk.Optional(pf);
                current=CircuitCurrents.Solve(kind,which,units,which==CircuitTarget.Volts?0:DesignUi.Read(volts),
                    which==CircuitTarget.Amps?0:DesignUi.Read(amps),which==CircuitTarget.Power?0:DesignUi.Read(power),currentPf);
                value.Text=which==CircuitTarget.Amps?CircuitDesk.A(current.Amps):which==CircuitTarget.Volts?DesignUi.F(current.Volts,"0.###")+" V":
                    DesignUi.F(current.Power(units),"0.####")+" "+unit.SelectedItem;
                detail.Foreground=DesignUi.Paper;
                detail.Text=(dc?"DC":kind==Circuit.ThreePhase?"평형 3상":"단상")+"  "+DesignUi.F(current.Volts,"0.###")+" V   ·   "+
                    CircuitDesk.A(current.Amps)+(dc?"":"   ·   "+DesignUi.F(current.Va/1000m,"0.####")+" kVA")+"   ·   "+
                    (current.Watts.HasValue?DesignUi.F(current.Watts.Value,"0.###")+" W":"유효전력은 역률 입력 후 표시");
                toMain.IsEnabled=kind==Circuit.ThreePhase && current.Amps>0 && current.Amps<=1000000;
                toCable.IsEnabled=current.Amps>=.000001m && currentPf.HasValue && current.Volts>=.001m && current.Volts<=1000 && current.Amps<=1000000;
                toCable.ToolTip=!currentPf.HasValue?"교류 전압강하에 사용할 역률을 입력하세요.":null;
            }
            catch(PlannerInputException ex){CircuitDesk.Error(value,detail,ex.Message);}
        }
    }

    internal sealed class ServoCircuitPanel : StackPanel
    {
        private readonly ComboBox motor=CalculatorUi.Choice("서보 모터 형번",0,DrawingAxis.Models.Select(a=>a.Motor).ToArray());
        private readonly TextBox qty=DesignUi.Box("동시 사용 축 수","1");
        private readonly ChoiceStrip reactor=new ChoiceStrip(0,"미사용","사용");
        private readonly TextBlock amp=DesignUi.Hint(""), ampDetail=DesignUi.Hint(""), inputs=DesignUi.Hint(""),
            manual=DesignUi.Hint(""), compatibility=DesignUi.Hint(""), total=DesignUi.Hint("");
        private readonly Button toMain;
        private decimal subtotal;
        internal ServoCircuitPanel(Action<decimal,string,decimal,decimal?> main)
        {
            AutomationProperties.SetName(amp,"대응 서보 앰프");
            Children.Add(CircuitDesk.Result(DesignUi.Hint("대응 서보 앰프 · 200 V급"),amp,ampDetail));
            var pick=new StackPanel();
            pick.Children.Add(CircuitDesk.Row(CalculatorUi.Field("모터 형번",motor),CalculatorUi.Field("동시 사용 축 수",qty)));
            inputs.Margin=new Thickness(0,12,0,3);
            pick.Children.Add(inputs);
            pick.Children.Add(total);
            Children.Add(CircuitDesk.Section("축당 전류",pick));
            var compare=new StackPanel();
            compare.Children.Add(CalculatorUi.Field("제조사 일반표 · 축별 MCCB",manual));
            compatibility.Margin=new Thickness(0,10,0,0);
            compare.Children.Add(compatibility);
            var links=new WrapPanel();
            links.Children.Add(CircuitDesk.Link("앰프 정격 ↗",CircuitCurrents.ServoManual+"#page=30"));
            links.Children.Add(CircuitDesk.Link("분기 선정표 ↗",CircuitCurrents.ServoManual+"#page=397"));
            links.Children.Add(CircuitDesk.Link("HF 호환표 ↗",CircuitCurrents.MotorMatch));
            links.Children.Add(CircuitDesk.Link("HG 조합표 ↗",MachineSizing.ServoGuide));
            links.Children.Add(CircuitDesk.Link("HF 모터 정격 ↗",CircuitCurrents.HfManual));
            compare.Children.Add(links);
            Children.Add(CircuitDesk.Section("분기 보호기 정격",compare,CalculatorUi.Field("역률 개선 리액터",reactor)));
            toMain=DesignUi.Action("서보 입력 소계를 메인으로",delegate { main(subtotal,motor.SelectedItem+" 주회로 입력",200,null); });
            toMain.HorizontalAlignment=HorizontalAlignment.Left;
            Children.Add(toMain);
            var group=new Expander {Header="여러 형번의 축 합산",Foreground=DesignUi.Paper,Margin=new Thickness(0,12,0,0),
                Content=AxisGroup(main)};
            Children.Add(group);
            motor.SelectionChanged+=delegate {qty.Text="1";Refresh();};
            qty.TextChanged+=delegate {Refresh();};
            reactor.Changed+=Refresh;
            Refresh();
        }
        internal void SelectFirstMotor() {motor.SelectedIndex=0;qty.Text="1";}
        private static FrameworkElement AxisGroup(Action<decimal,string,decimal,decimal?> main)
        {
            var body=new StackPanel();
            var counts=new TextBox[DrawingAxis.Models.Length];
            var value=DesignUi.Hint("");
            value.Foreground=DesignUi.Mint;
            decimal groupAmps=0;
            var transfer=DesignUi.Action("축 구성 합계를 메인으로",delegate {main(groupAmps,"여러 축의 주회로 입력",200,null);});
            transfer.HorizontalAlignment=HorizontalAlignment.Left;
            for(int i=0;i<counts.Length;i++){
                var model=DrawingAxis.Models[i];
                var box=DesignUi.Box(model.Motor+" 합산 축 수",i==0?"1":"0");
                counts[i]=box;
                body.Children.Add(CircuitDesk.Row(DesignUi.Hint(model.Motor+"   ·   축당 "+CircuitDesk.A(model.InputA)),box));
            }
            Action update=delegate {
                groupAmps=0;
                transfer.IsEnabled=false;
                try {
                    for(int i=0;i<counts.Length;i++){
                        var n=CircuitCurrents.Between(DesignUi.Read(counts[i]),0,999,"합산 축 수");
                        if(n!=Decimal.Truncate(n))throw new PlannerInputException("합산 축 수는 정수로 입력하세요.");
                        groupAmps+=DrawingAxis.Models[i].InputA*n;
                    }
                    value.Text="3상 서보 주회로 합계   "+CircuitDesk.A(groupAmps);
                    value.Foreground=DesignUi.Mint;
                    transfer.IsEnabled=groupAmps>0;
                }catch(PlannerInputException ex){value.Text=ex.Message;
                value.Foreground=Ui.Warning;}
            };
            foreach(var count in counts)count.TextChanged+=delegate {update();};
            var examples=new WrapPanel();
            Action<bool> sample=delegate(bool mixed) {
                foreach(var box in counts)box.Text="0";
                if(mixed){counts[3].Text="1";counts[4].Text="1";}else counts[0].Text="1";
            };
            examples.Children.Add(DesignUi.Action("단일 축 예시",delegate {sample(false);}));
            var mixedAxes=DesignUi.Action("두 형번 합산 예시",delegate {sample(true);});
            mixedAxes.Margin=new Thickness(5,0,0,0);
            examples.Children.Add(mixedAxes);
            value.Margin=new Thickness(0,8,0,8);
            body.Children.Insert(0,examples);
            body.Children.Insert(1,value);
            body.Children.Insert(2,transfer);
            update();
            return DesignUi.Card(body);
        }
        private void Refresh()
        {
            var axis=DrawingAxis.Models[motor.SelectedIndex];
            amp.Text=axis.Amplifier+"   ·   "+DesignUi.F(axis.DriveKw)+" kW급";
            ampDetail.Text=axis.Motor+"   ·   모터 정격출력 "+DesignUi.F(axis.ShaftKw)+" kW";
            inputs.Text="3상 AC 200–240 V    ·    축당 주회로 입력 "+CircuitDesk.A(axis.InputA)+"    ·    앰프 출력 정격 "+CircuitDesk.A(axis.OutputA);
            manual.Text=CircuitDesk.A(reactor.Selected==0?axis.WithoutReactor:axis.WithReactor)+"   ·   SH030106 §11.10, 11-76쪽";
            compatibility.Text=(axis.Motor.StartsWith("HF-",StringComparison.Ordinal)?"HF 조합은 앰프 SW A8 이상, -RJ020 제외. ":"")+
                "보호기 종류와 적용 인증에 따라 선정표가 달라집니다. UL/CSA 설비는 매뉴얼 부록 4와 제품별 설치 지침을 확인하세요.";
            total.Foreground=DesignUi.Mint;
            toMain.IsEnabled=false;
            try {
                decimal count=CircuitCurrents.Between(DesignUi.Read(qty),1,999,"축 수");
                if (count!=Decimal.Truncate(count)) throw new PlannerInputException("축 수는 정수로 입력하세요.");
                subtotal=axis.InputA*count;
                total.Text=DesignUi.F(count)+"축 주회로 입력 소계   "+CircuitDesk.A(subtotal)+"    ·    제어전원·보조부하 별도";
                toMain.IsEnabled=true;
            } catch(PlannerInputException ex){total.Text=ex.Message;
            total.Foreground=Ui.Warning;}
        }
    }

    internal sealed class MainCircuitPanel : StackPanel
    {
        private readonly TextBox line=DesignUi.Box("기준 선전류","20"), other=DesignUi.Box("나머지 동시 AC 부하","0"),
            reserve=DesignUi.Box("메인 설계 여유","25"), cap=DesignUi.Box("허용 상한 전류","");
        private readonly TextBox voltage=DesignUi.Box("인입 선간 전압","380"),pf=DesignUi.Box("인입 역률","");
        private readonly TextBlock value=DesignUi.Hint(""),detail=DesignUi.Hint(""),origin=DesignUi.Hint(""), math=DesignUi.Hint("");
        private readonly Button verify;
        private decimal ampsForCable,voltsForCable,pfForCable;
        private decimal? tripForCable;
        internal MainCircuitPanel(Action<Circuit,decimal,decimal,decimal,decimal?> cable)
        {
            AutomationProperties.SetName(value,"메인 AT 후보");
            Children.Add(CircuitDesk.Result(DesignUi.Hint("메인 차단기 정격전류 후보 · Eaton NZMB1-AF-NA"),value,detail));
            var form=new StackPanel();
            form.Children.Add(CircuitDesk.Row(CalculatorUi.Field("기준 선전류 (A)",line),CalculatorUi.Field("나머지 동시 AC 입력 (A)",other)));
            form.Children.Add(CircuitDesk.Row(CalculatorUi.Field("설계 여유 (%)",DesignUi.Locked(reserve)),CalculatorUi.Field("전선·기기 허용 상한 (A, 선택)",cap)));
            origin.Margin=new Thickness(0,12,0,0);
            form.Children.Add(origin);
            math.Margin=new Thickness(0,6,0,0);
            form.Children.Add(math);
            Children.Add(CircuitDesk.Section("3상 AC 인입 · 그룹 회로",form,DesignUi.Action("인입 전류 연습값",delegate {Example();})));
            var wiring=new StackPanel();
            wiring.Children.Add(CircuitDesk.Row(CalculatorUi.Field("선간 전압 (V)",voltage),CalculatorUi.Field("선로 역률 PF",pf)));
            verify=DesignUi.Action("설계전류와 AT로 전압강하 검증",delegate {cable(Circuit.ThreePhase,voltsForCable,ampsForCable,pfForCable,tripForCable);});
            verify.HorizontalAlignment=HorizontalAlignment.Left;
            verify.Margin=new Thickness(0,8,0,0);
            wiring.Children.Add(verify);
            Children.Add(CircuitDesk.Section("케이블로 이어서 검토",wiring));
            var notes=new StackPanel();
            var hint=DesignUi.Hint("3상 인입은 최대 부하 상의 선전류를 사용하세요. 나머지 부하는 같은 상에 동시에 흐르는 AC 입력분만 더합니다. 24 V 분기는 SMPS의 AC 입력으로 환산해 반영합니다.");
            hint.Margin=new Thickness(0,8,0,5);
            notes.Children.Add(hint);
            notes.Children.Add(DesignUi.Hint("목록은 20–125 A 고정 트립입니다. 설치점 예상 단락전류, 계통 접지, 전선 허용전류, 돌입 및 하위 보호기와의 협조는 개별 확인 항목입니다."));
            notes.Children.Add(CircuitDesk.Link("Eaton NZM 정격표 ↗",CircuitCurrents.EatonCatalog));
            Children.Add(CircuitDesk.Section("보호기 검토 조건",notes));
            foreach (var box in new[]{line,other,reserve,cap,voltage,pf}) box.TextChanged+=delegate {Refresh();};
            Example();
        }
        internal void Example()
        {
            origin.Text="연습 입력 · 3상 380 V / 선전류 20 A";
            line.Text="20";
            other.Text="0";
            reserve.Text="25";
            cap.Text="";
            voltage.Text="380";
            pf.Text="";
            Refresh();
        }
        internal void FromBranch(decimal amps,string name,decimal volts,decimal? factor)
        {
            origin.Text="가져온 소계   "+name+"   ·   남은 동시 부하가 없으면 0을 입력하세요.";
            line.Text=amps.ToString(CultureInfo.InvariantCulture);
            other.Text="";
            cap.Text="";
            voltage.Text=volts.ToString(CultureInfo.InvariantCulture);
            pf.Text=factor.HasValue?factor.Value.ToString(CultureInfo.InvariantCulture):"";
            Refresh();
        }
        private void Refresh()
        {
            math.Text="";
            verify.IsEnabled=false;
            verify.ToolTip="전압과 역률을 입력하고 정격 후보를 확인하세요.";
            try
            {
                decimal baseA=CircuitCurrents.Between(DesignUi.Read(line),0,1000000,"기준 선전류");
                decimal extra=CircuitCurrents.Between(DesignUi.Read(other),0,1000000,"나머지 동시 AC 입력");
                decimal margin=DesignUi.Read(reserve);
                decimal design=CircuitCurrents.DesignCurrent(baseA+extra,margin);
                if(design<=0)throw new PlannerInputException("0보다 큰 부하 전류를 입력하세요.");
                decimal? trip=CircuitCurrents.NextTrip(CircuitCurrents.MainTrips,design,CircuitDesk.Optional(cap));
                math.Text="("+DesignUi.F(baseA,"0.####")+" + "+DesignUi.F(extra,"0.####")+") A × (1 + "+DesignUi.F(margin)+" / 100) = "+CircuitDesk.A(design);
                value.Text=trip.HasValue?CircuitDesk.A(trip.Value):"후보 없음";
                detail.Text=trip.HasValue?"설계전류 "+CircuitDesk.A(design)+"   ·   NZMB1-AF"+DesignUi.F(trip.Value)+"-NA":
                    "설계전류 "+CircuitDesk.A(design)+"를 만족하는 정격이 목록·허용 상한 범위에 없습니다.";
                detail.Foreground=trip.HasValue?DesignUi.Paper:Ui.Warning;
                if(trip.HasValue){
                    try {
                        voltsForCable=CircuitCurrents.Between(DesignUi.Read(voltage),.001m,1000,"선간 전압");
                        pfForCable=CircuitCurrents.Between(DesignUi.Read(pf),.0001m,1,"역률");
                        ampsForCable=design;
                        tripForCable=trip;
                        verify.IsEnabled=true;
                        verify.ToolTip=null;
                    }catch(PlannerInputException ex){verify.ToolTip=ex.Message;}
                }
            }catch(PlannerInputException ex){CircuitDesk.Error(value,detail,ex.Message);}
        }
    }
}
