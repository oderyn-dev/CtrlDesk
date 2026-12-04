using System;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace CtrlDesk
{
    internal sealed class VoltageDropPanel : StackPanel
    {
        private readonly ChoiceStrip circuit=new ChoiceStrip(0,"DC 2선","단상 2선","평형 3상");
        private readonly TextBox volts=DesignUi.Box("회로 전압 V","24"),amps=DesignUi.Box("설계전류 A","2"),
            length=DesignUi.Box("회선 편도 길이 m","10"),limit=DesignUi.Box("허용 전압강하 %","3"),pf=DesignUi.Box("회로 역률","0.85"),
            temp=DesignUi.Box("운전 도체온도 °C","70"),reactance=DesignUi.Box("리액턴스 Ω/km","0.08"),
            correction=DesignUi.Box("허용전류 보정계수","1"),protection=DesignUi.Box("보호기 정격 A","");
        private readonly ComboBox family=CalculatorUi.Choice("검증 케이블 종류",0,"UL 1015 · ONAMBA 단심선","KVC-36 · KURAMO 멀티케이블","IEC · 장비 동력선"),
            start=CalculatorUi.Choice("검증 시작 규격",0,"자동 · 허용전류 기준"), cores=CalculatorUi.Choice("검증 케이블 전체 심수",2,
                CableSizing.MulticoreCounts.Select(n=>n+"심").ToArray()), route=CalculatorUi.Choice("검증 포설 방식",1,"B1 · 단심 덕트","B2 · 다심 덕트","C · 벽면 고정","E · 개방 트레이"),
            ambient=CalculatorUi.Choice("검증 주위 온도",0,"30 °C","35 °C","40 °C","45 °C","50 °C","55 °C","60 °C");
        private readonly TextBlock initialSize=DesignUi.Title(""), finalSize=DesignUi.Title(""), finalCaption=Ui.Text("",12,DesignUi.Paper,true),
            initialDetails=DesignUi.Hint(""), finalDetails=DesignUi.Hint(""), problem=DesignUi.Hint(""), assumptions=DesignUi.Hint(""),
            context=DesignUi.Hint("");
        private readonly FrameworkElement coreField,routeField,ambientField,pfField,xField;
        private readonly Button copy, source;
        private bool changing;
        private decimal? feederAmps, feederPf;
        internal DropResult Result {get;private set;}
        internal VoltageDropPanel()
        {
            var head=new DockPanel();
            copy=DesignUi.Action("검증 결과 복사",delegate{Copy();});
            DockPanel.SetDock(copy,Dock.Right);
            head.Children.Add(copy);
            head.Children.Add(DesignUi.Title("전압강하 · 케이블 검증"));
            Children.Add(head);
            context.Text="회선 편도 길이로 현재 규격과 상향 후보를 비교합니다.";
            context.Margin=new Thickness(0,3,0,12);
            Children.Add(context);
            var left=ResultTile(Ui.Text("시작 규격",12,DesignUi.Muted,true),initialSize,initialDetails);
            var right=ResultTile(finalCaption,finalSize,finalDetails);
            right.Background=DesignUi.BluePanel;
            Children.Add(DesignUi.Columns(left,right,9));
            problem.Margin=new Thickness(0,4,0,0);
            Children.Add(problem);
            var body=new StackPanel();
            body.Children.Add(DesignUi.Heading("회선 조건",circuit));
            body.Children.Add(Row(CalculatorUi.Field("회로 전압 (V · 3상은 선간)",volts),CalculatorUi.Field("설계전류 (A)",amps)));
            body.Children.Add(Row(CalculatorUi.Field("편도 길이 (m)",length),CalculatorUi.Field("허용 전압강하 (%)",DesignUi.Locked(limit))));
            body.Children.Add(Row(CalculatorUi.Field("케이블 종류",family),CalculatorUi.Field("검증할 시작 규격",start)));
            coreField=CalculatorUi.Field("전체 심수",cores);
            routeField=CalculatorUi.Field("포설 방식",route);
            ambientField=CalculatorUi.Field("주위 온도",ambient);
            var slot=new Grid();
            slot.Children.Add(coreField);
            slot.Children.Add(routeField);
            pfField=CalculatorUi.Field("역률 (지상)",DesignUi.Locked(pf));
            body.Children.Add(Row(slot,ambientField));
            var extra=new StackPanel();
            body.Children.Add(pfField);
            xField=CalculatorUi.Field("선로 리액턴스 (Ω/km)",DesignUi.Locked(reactance));
            extra.Children.Add(Row(CalculatorUi.Field("운전 도체온도 (°C)",DesignUi.Locked(temp)),xField));
            body.Children.Add(Row(CalculatorUi.Field("보호기 정격 (A, 선택)",protection),CalculatorUi.Field("허용전류 추가 보정 (0 초과 ~ 1)",DesignUi.Locked(correction))));
            assumptions.Margin=new Thickness(0,5,0,0);
            extra.Children.Add(assumptions);
            var links=new WrapPanel();
            source=Ui.Button("제품표 ↗",delegate { OpenReference(false); },null,DesignUi.Blue);
            links.Children.Add(source);
            links.Children.Add(Ui.Button("전압강하 산식 ↗",delegate{OpenReference(true);},null,DesignUi.Blue));
            extra.Children.Add(links);
            var more=new Expander {Header="도체온도 · 포설 보정 · 산식",Foreground=DesignUi.Muted,Content=extra,Margin=new Thickness(0,10,0,0)};
            body.Children.Add(more);
            var card=DesignUi.Card(body);
            card.Margin=new Thickness(0,8,0,0);
            Children.Add(card);
            circuit.Changed+=delegate { if(changing)return;changing=true;volts.Text=circuit.Selected==0?"24":circuit.Selected==1?"220":"380";
                changing=false;
                Update(); };
            family.SelectionChanged+=delegate { if(changing)return; changing=true;ambient.SelectedIndex=family.SelectedIndex==2?2:0;
                changing=false;
                RefreshSizes(); };
            cores.SelectionChanged+=delegate {if(!changing) RefreshSizes();};
            foreach(var c in new[]{start,route,ambient}) c.SelectionChanged+=delegate{Update();};
            foreach(var box in new[]{volts,length,limit,temp,reactance,correction,protection}) box.TextChanged+=delegate{Update();};
            amps.TextChanged+=delegate { if(!changing){feederAmps=null; amps.ToolTip=null;Update();} };
            pf.TextChanged+=delegate { if(!changing){feederPf=null; pf.ToolTip=null;Update();} };
            RefreshSizes();
        }
        private static Border ResultTile(TextBlock label,TextBlock size,TextBlock details)
        {var s=new StackPanel();s.Children.Add(label);size.FontSize=22;size.TextWrapping=TextWrapping.Wrap;size.Margin=new Thickness(0,4,0,4);
            s.Children.Add(size);
            s.Children.Add(details);
            return DesignUi.Card(s);}
        private static Grid Row(UIElement a,UIElement b)
        {var r=DesignUi.Columns(a,b);r.Margin=new Thickness(0,8,0,0);return r;}
        private DropInputs BaseInputs()
        {return new DropInputs {Cable=(DropCable)family.SelectedIndex,Circuit=(Circuit)circuit.Selected,Cores=CableSizing.MulticoreCounts[cores.SelectedIndex],
            Route=(CableRoute)route.SelectedIndex,Ambient=30+5*ambient.SelectedIndex,Derating=1};}
        private void RefreshSizes()
        {
            changing=true;
            try {var options=BaseInputs().Options();start.ItemsSource=new[]{"자동 · 허용전류 기준"}.Concat(options.Select(x=>x.Size+" · "+x.AlternateSize)).ToArray();
                start.SelectedIndex=0;}finally{changing=false;}Update();
        }
        internal void SetSpan(decimal metres,decimal percent)
        {length.Text=metres.ToString(CultureInfo.InvariantCulture);limit.Text=percent.ToString(CultureInfo.InvariantCulture);}
        internal void FromFeeder(FeederResult r)
        { FromCircuit(r.Phase,r.Volts,r.DesignAmps,r.PowerFactor,r.Breaker==null?(decimal?)null:r.Trip,"부하 산정"); }
        internal void FromCircuit(Circuit phase,decimal v,decimal a,decimal factor,decimal? trip,string origin)
        {
            changing=true;
            try {circuit.Selected=(int)phase;family.SelectedIndex=phase==Circuit.Dc?0:2;ambient.SelectedIndex=family.SelectedIndex==2?2:0;
                volts.Text=v.ToString(CultureInfo.InvariantCulture);
                feederAmps=a;
                feederPf=factor;
                amps.Text=DesignUi.F(a,a<.001m?"0.######":"0.###");
                pf.Text=DesignUi.F(factor,"0.####");
                amps.ToolTip="검증에 사용한 설계전류 "+a.ToString(CultureInfo.InvariantCulture)+" A";
                pf.ToolTip="검증에 사용한 역률 "+factor.ToString(CultureInfo.InvariantCulture);
                protection.Text=trip.HasValue?DesignUi.F(trip.Value):"";
                context.Text=origin+"에서 가져온 회선입니다. 현장 편도 길이와 시작 규격을 확인하세요.";
            }finally{changing=false;}RefreshSizes();
        }
        private void Update()
        {
            if(changing) return;
            var i=BaseInputs();
            bool ac=i.Circuit!=Circuit.Dc;
            coreField.Visibility=Visible(i.Cable==DropCable.Multicore);
            routeField.Visibility=Visible(i.Cable==DropCable.Metric);
            ambientField.Visibility=Visible(i.Cable!=DropCable.Hookup);
            pfField.Visibility=xField.Visibility=Visible(ac);
            problem.Text="";
            problem.Visibility=Visibility.Collapsed;
            var table=i.Cable==DropCable.Hookup?"ONAMBA UL 1015 · 30 °C 제품표":i.Cable==DropCable.Multicore?"KURAMO KVC-36 · 공기 중 1본, 심선당 전류":"IEC 60204-1 허용전류 · PVC 부하도체 3개 / IEC 60228 연동선 5등급 R20";
            assumptions.Text=table+"\n강하식  "+(!ac?"2 × I × L × R":i.Circuit==Circuit.ThreePhase?"√3 × I × L × (R cosφ + X sinφ)":"2 × I × L × (R cosφ + X sinφ)")+
                "   ·   L은 편도 km, R은 운전온도 보정값입니다. AC는 정현파 정상 운전의 근사값입니다.";
            try {
                i.Amps=feederAmps??DesignUi.Read(amps);
                i.Volts=DesignUi.Read(volts);
                i.Length=DesignUi.Read(length);
                i.Limit=DesignUi.Read(limit);
                i.Derating=DesignUi.Read(correction);
                i.ConductorTemp=DesignUi.Read(temp);
                i.PowerFactor=ac?(feederPf??DesignUi.Read(pf)):1;
                i.Reactance=ac?DesignUi.Read(reactance):0;
                i.ProtectionAmps=String.IsNullOrWhiteSpace(protection.Text)?0:DesignUi.Read(protection);
                var r=VoltageDrop.Check(i,i.Options(),start.SelectedIndex-1);
                Result=r;
                initialSize.Text=r.Start.Wire.Size;
                initialDetails.Text=Details(r.Start)+"\n"+Verdict(r.Start,i);
                if(r.Choice!=null) {
                    finalCaption.Text=r.Start==r.Choice?"현재 규격 유지":"자동 상향 후보";
                    finalSize.Text=r.Choice.Wire.Size;
                    finalDetails.Text=Details(r.Choice)+"\n허용전류 "+DesignUi.F(r.Choice.Wire.Permitted)+" A · "+DesignUi.F(i.Limit)+"% 이내";
                } else {finalCaption.Text="검증 결과";
                finalSize.Text="표 범위 초과";
                finalDetails.Text="이 제품표에서 조건을 모두 만족하는 상위 규격이 없습니다.";}
                copy.IsEnabled=true;
            } catch(PlannerInputException e) {Invalid(e.Message);}catch(OverflowException){Invalid("입력 값이 계산 범위를 벗어났습니다.");}
        }
        private static Visibility Visible(bool show){return show?Visibility.Visible:Visibility.Collapsed;}
        private static string Details(DropReading r)
        {return r.Wire.AlternateSize+"\n강하 "+DesignUi.F(r.DropVolts,"0.###")+" V  ·  "+DesignUi.F(r.Percent,"0.###")+"%";}
        private static string Verdict(DropReading r,DropInputs i)
        {
            if(r.Passes)return "허용전류 "+DesignUi.F(r.Wire.Permitted)+" A · 기준 충족";
            return String.Join(" · ",new[]{r.MeetsCurrent?null:"허용전류 부족",r.MeetsVoltage?null:"제품 정격전압 초과",r.MeetsDrop?null:DesignUi.F(i.Limit)+"% 초과"}.Where(s=>s!=null));
        }
        private void Invalid(string msg)
        {Result=null;copy.IsEnabled=false;initialSize.Text=finalSize.Text="—";initialDetails.Text=finalDetails.Text="";finalCaption.Text="검증 결과";
            problem.Text=msg;
            problem.Foreground=Ui.Warning;
            problem.Visibility=Visibility.Visible;}
        private void Copy()
        {
            var text=family.Text+"\r\n계통\t"+LoadDashboard.CircuitName((Circuit)circuit.Selected)+" "+volts.Text+" V\r\n설계전류\t"+amps.Text+" A\r\n편도 길이\t"+
                length.Text+" m\r\n허용 강하\t"+limit.Text+"%\r\n시작\t"+initialSize.Text+" · "+initialDetails.Text.Replace("\n"," · ")+
                "\r\n"+finalCaption.Text+"\t"+finalSize.Text+" · "+finalDetails.Text.Replace("\n"," · ");
            try {Clipboard.SetText(text);problem.Text="검증 결과를 복사했습니다.";problem.Foreground=DesignUi.Mint;}
            catch(System.Runtime.InteropServices.ExternalException){problem.Text="클립보드가 사용 중입니다. 다시 복사해 주세요.";problem.Foreground=Ui.Warning;}
            problem.Visibility=Visibility.Visible;
        }
        private void OpenReference(bool formula)
        {
            var uri=formula?VoltageDrop.Reference:family.SelectedIndex==0?"https://www.onamba.co.jp/products/wire-cable-products/772/":
                family.SelectedIndex==1?"https://www.kuramo.co.jp/catalog_e/fa/kvc_36.pdf#page=2":"https://webstore.iec.ch/en/publication/71256";
            try{DesktopLink.Open(new Uri(uri));}catch(PlannerInputException e){problem.Text=e.Message;problem.Foreground=Ui.Warning;problem.Visibility=Visibility.Visible;}
        }
    }
}
