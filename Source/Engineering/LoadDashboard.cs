using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace CtrlDesk
{
    public sealed class FeederPreset
    {
        public string Name { get; set; }
        public decimal Demand { get; set; }
        public decimal Diversity { get; set; }
        public decimal Safety { get; set; }
        public decimal Pf { get; set; }
        public int Supply { get; set; }
    }

    internal sealed class LoadDashboard : StackPanel
    {
        private sealed class Tile
        {
            internal readonly Border View;
            private readonly TextBlock value, unit, detail;
            internal Tile(string title,bool accent)
            {
                var content=new StackPanel();
                content.Children.Add(Ui.Text(title,12,accent?DesignUi.Paper:DesignUi.Muted,true));
                var line=new StackPanel {Orientation=Orientation.Horizontal,Margin=new Thickness(0,1,0,1)};
                value=Ui.Text("—",32,DesignUi.Paper,true);
                value.FontFamily=DesignUi.Digits;
                AutomationProperties.SetName(value,title+" 결과");
                unit=Ui.Text("",13,accent?DesignUi.Paper:DesignUi.Muted);
                unit.Margin=new Thickness(4,0,0,5);
                unit.VerticalAlignment=VerticalAlignment.Bottom;
                line.Children.Add(value);
                line.Children.Add(unit);
                content.Children.Add(line);
                detail=Ui.Text("",11,accent?DesignUi.Paper:DesignUi.Muted);
                detail.TextTrimming=TextTrimming.CharacterEllipsis;
                content.Children.Add(detail);
                View=DesignUi.Card(content);
                if(accent) View.Background=DesignUi.BluePanel;
            }
            internal void Set(string number,string suffix,string note)
            {value.Text=number;unit.Text=suffix;detail.Text=note;detail.ToolTip=note;View.ToolTip=note;}
        }
        private readonly Tile peak=new Tile("피크 부하 용량",false), current=new Tile("안전율 반영 설계전류",false),
            breaker=new Tile("차단기 정격 후보",true);
        private readonly LoadChart chart=new LoadChart();
        private readonly ChoiceStrip mode=new ChoiceStrip(0,"총용량","부하별"), basis=new ChoiceStrip(0,"kW","kVA"),
            system=new ChoiceStrip(0,"3상 380 V","3상 220 V","단상 220 V","DC 24 V");
        private readonly DesignDial capacity=new DesignDial("설비 합계","kW",100,0,500,1),
            demand=new DesignDial("수용률","%",80,0,100,1), diversity=new DesignDial("부등률","",1.20m,1,3,.01m).Locked(),
            safety=new DesignDial("안전율","",1.25m,1,2,.01m).Locked(), pf=new DesignDial("역률","",.85m,.01m,1,.01m).Locked();
        private readonly LoadSchedule schedule=new LoadSchedule();
        private readonly TextBox fault=DesignUi.Box("예상 단락전류(kA)",""), presetName=DesignUi.Box("조건 이름","");
        private readonly ComboBox presets=CalculatorUi.Choice("저장한 조건",-1);
        private readonly TextBlock status=DesignUi.Hint(""), presetStatus=DesignUi.Hint(""), method=DesignUi.Hint(""), intro=DesignUi.Hint("");
        private readonly Button toCable,copy;
        private readonly Grid quickControls, pfControls;
        private readonly string presetPath;
        private List<FeederPreset> saved=new List<FeederPreset>();
        private bool changing, presetReadFailed;
        internal FeederResult Result {get;private set;}

        internal LoadDashboard(Action<FeederResult> openCable,string presetFile=null)
        {
            presetPath=presetFile??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"WorkCalendar","feeder-presets.json");
            var head=new DockPanel();
            DockPanel.SetDock(mode,Dock.Right);
            head.Children.Add(mode);
            head.Children.Add(DesignUi.Title("전장설계 산출 계산기"));
            Children.Add(head);
            intro.Margin=new Thickness(1,2,0,13);
            Children.Add(intro);
            var tiles=new UniformGrid {Rows=1,Columns=3};
            peak.View.Margin=new Thickness(0,0,4,0);
            current.View.Margin=new Thickness(4,0,4,0);
            breaker.View.Margin=new Thickness(4,0,0,0);
            tiles.Children.Add(peak.View);
            tiles.Children.Add(current.View);
            tiles.Children.Add(breaker.View);
            Children.Add(tiles);
            var plot=new StackPanel();
            copy=DesignUi.Action("결과 복사",delegate { Copy(); });
            plot.Children.Add(DesignUi.Heading("단계별 부하 전류",copy));
            chart.Margin=new Thickness(0,10,0,0);
            plot.Children.Add(chart);
            var plotCard=DesignUi.Card(plot);
            plotCard.Margin=new Thickness(0,9,0,9);
            Children.Add(plotCard);
            var controls=new StackPanel();
            controls.Children.Add(DesignUi.Heading("설계 조건",basis));
            quickControls=DesignUi.Columns(capacity,demand,30);
            quickControls.Margin=new Thickness(0,9,0,3);
            controls.Children.Add(quickControls);
            controls.Children.Add(schedule);
            var factors=DesignUi.Columns(diversity,safety,30);
            factors.Margin=new Thickness(0,5,0,3);
            controls.Children.Add(factors);
            pfControls=new Grid();
            pfControls.Children.Add(pf);
            var circuitRow=new DockPanel {Margin=new Thickness(0,6,0,0)};
            DockPanel.SetDock(pfControls,Dock.Left);
            pfControls.Width=175;
            pfControls.Margin=new Thickness(0,0,18,0);
            circuitRow.Children.Add(pfControls);
            var supply=new StackPanel {HorizontalAlignment=HorizontalAlignment.Right};
            supply.Children.Add(Ui.Text("계통 전압",12,DesignUi.Paper,true));
            system.Margin=new Thickness(0,4,0,0);
            supply.Children.Add(system);
            circuitRow.Children.Add(supply);
            controls.Children.Add(circuitRow);
            Children.Add(DesignUi.Card(controls));
            status.Margin=new Thickness(1,5,1,0);
            status.Foreground=Ui.Warning;
            Children.Add(status);
            toCable=DesignUi.Action("전압강하 · 케이블 검증  →",delegate { if(Result!=null) openCable(Result); });
            var foot=new DockPanel {Margin=new Thickness(0,9,0,0)};
            DockPanel.SetDock(toCable,Dock.Right);
            foot.Children.Add(toCable);
            method.Margin=new Thickness(1,0,8,0);
            foot.Children.Add(method);
            Children.Add(foot);
            var extra=new StackPanel();
            extra.Margin=new Thickness(2,8,2,0);
            extra.Children.Add(CalculatorUi.Field("설치점 예상 단락전류 (kA, 선택) · 입력하면 Icu 조건도 검토합니다",fault));
            extra.Children.Add(DesignUi.Hint("계통 단락전류는 수전 자료를 사용하세요. 정격전류 후보는 기동·트립 곡선, 전선 보호와 선택협조를 별도로 검토합니다."));
            var catalog=Ui.Button("Mitsubishi Electric · WS-V 정격표 ↗",delegate { OpenCatalog(); },null,DesignUi.Blue);
            catalog.HorizontalAlignment=HorizontalAlignment.Left;
            extra.Children.Add(catalog);
            var presetFields=DesignUi.Columns(CalculatorUi.Field("고객사·설비 조건 이름",presetName),CalculatorUi.Field("저장한 조건",presets));
            extra.Children.Add(presetFields);
            var save=DesignUi.Action("현재 조건 저장",delegate { SavePreset(); });
            var recall=DesignUi.Action("선택한 조건 적용",delegate { RecallPreset(); });
            var actions=DesignUi.Columns(save,recall);
            actions.Margin=new Thickness(0,6,0,3);
            extra.Children.Add(actions);
            extra.Children.Add(presetStatus);
            var exp=new Expander {Header="단락전류 검토 · 조건 프리셋",Content=extra,Foreground=DesignUi.Muted,Margin=new Thickness(0,7,0,0)};
            Children.Add(exp);
            ReadPresets();
            foreach(var dial in new[]{capacity,demand,diversity,safety,pf}) dial.Changed+=Update;
            mode.Changed+=Update;
            basis.Changed+=Update;
            system.Changed+=Update;
            schedule.Changed+=Update;
            fault.TextChanged+=delegate{Update();};
            capacity.Slider.ToolTip="0~500 빠른 조절 · 더 큰 설비는 숫자로 입력";
            diversity.ToolTip="각 부하의 개별 최대 합계 ÷ 그룹 동시 최대. 수용률에 이미 동시성이 포함되면 1을 사용하세요.";
            safety.ToolTip="피크 전류에 적용할 설계 여유 배수";
            Update();
        }

        internal void ApplyScenario(FeederScenario values)
        {
            changing=true;
            try {
                mode.Selected=0;
                basis.Selected=values.Apparent?1:0;
                system.Selected=values.Supply;
                capacity.Entry.Text=values.Rating.ToString(CultureInfo.InvariantCulture);
                pf.Entry.Text=values.Pf.ToString(CultureInfo.InvariantCulture);
                demand.Entry.Text=values.Demand.ToString(CultureInfo.InvariantCulture);
                diversity.Entry.Text=values.Diversity.ToString(CultureInfo.InvariantCulture);
                safety.Entry.Text=values.Safety.ToString(CultureInfo.InvariantCulture);
                fault.Text="";
            }finally{changing=false;}Update();
        }

        private void Update()
        {
            if(changing) return;
            bool quick=mode.Selected==0, dc=system.Selected==3, apparent=basis.Selected==1 && !dc;
            quickControls.Visibility=quick?Visibility.Visible:Visibility.Collapsed;
            schedule.Visibility=quick?Visibility.Collapsed:Visibility.Visible;
            basis.Visibility=quick && !dc?Visibility.Visible:Visibility.Collapsed;
            schedule.SetDc(dc);
            pfControls.Visibility=quick && !dc?Visibility.Visible:Visibility.Collapsed;
            fault.IsEnabled=!dc;
            capacity.Unit.Text=apparent?"kVA":"kW";
            intro.Text=quick?"숫자를 직접 입력하거나 슬라이더로 설계 조건을 조정하세요.":"명판의 정격 기준과 수량을 입력하세요. 출력 kW에는 효율을 적용합니다.";
            status.Text="";
            status.Visibility=Visibility.Collapsed;
            try
            {
                var load=quick?FeederLoad.Quick(DesignUi.Read(capacity.Entry),apparent,dc?1:DesignUi.Read(pf.Entry),DesignUi.Read(demand.Entry)):
                    FeederLoad.Equipment(schedule.Read());
                decimal? faultKa=dc || String.IsNullOrWhiteSpace(fault.Text)?(decimal?)null:DesignUi.Read(fault);
                var r=FeederLoad.Design(load,DesignUi.Read(diversity.Entry),DesignUi.Read(safety.Entry),system.Selected,faultKa);
                Result=r;
                peak.Set(DesignUi.F(dc?r.PeakKw:r.PeakKva,"#,##0.0"),dc?"kW":"kVA",dc?"직류 부하":DesignUi.F(r.PeakKw,"#,##0.0")+" kW 유효전력");
                current.Set(DesignUi.F(r.DesignAmps,"#,##0.0"),"A",CircuitName(r.Phase)+" "+r.Volts+" V");
                if(r.Breaker!=null)
                {
                    breaker.Set(r.Trip.ToString(),"AT",r.Breaker.Model+"  ·  "+(faultKa.HasValue?"Icu 충족":"단락전류 미입력"));
                    breaker.View.ToolTip=r.Breaker.Model+" · "+r.Trip+" AT · 제품표 Icu / Ics "+r.Breaker.Icu+" / "+r.Breaker.Ics+" kA\n"+
                        (faultKa.HasValue?"설치점 예상 단락전류 "+DesignUi.F(faultKa.Value)+" kA":"설치점 예상 단락전류를 입력하면 차단용량을 대조합니다.");
                }
                else breaker.Set("—","",dc?"직류 보호기기 별도 선정":r.DesignAmps==0?"부하 없음":r.Trip==0?"630 A 표 범위 초과":"Icu 조건 후보 없음");
                var formula=r.Phase==Circuit.ThreePhase?"√3 × "+r.Volts:r.Volts.ToString();
                method.Text="설계전류 = 피크 "+(dc?"kW":"kVA")+" × 1,000 ÷ ("+formula+") × "+DesignUi.F(DesignUi.Read(safety.Entry));
                if(faultKa.HasValue && r.Breaker!=null)
                    Notice("예상 단락전류 "+DesignUi.F(faultKa.Value)+" kA  ·  "+r.Breaker.Model+" Icu / Ics "+r.Breaker.Icu+" / "+r.Breaker.Ics+" kA",DesignUi.Mint);
                else if(!dc && r.DesignAmps>0 && r.Breaker==null)
                    Notice(r.Trip==0?"입력 전류가 수록한 고정 정격 범위를 초과합니다.":"정격 "+r.Trip+" AT에서 예상 단락전류를 만족하는 수록 모델이 없습니다.",Ui.Warning);
                chart.Set(r);
                toCable.IsEnabled=r.DesignAmps>0;
                copy.IsEnabled=true;
            }
            catch(PlannerInputException e) { Invalid(e.Message); }
            catch(OverflowException) { Invalid("입력 숫자가 계산 범위를 벗어났습니다."); }
        }
        internal static string CircuitName(Circuit circuit) {return circuit==Circuit.Dc?"DC":circuit==Circuit.SinglePhase?"단상":"3상";}
        private void Invalid(string message)
        {
            Result=null;
            peak.Set("—","","");
            current.Set("—","","");
            breaker.Set("—","","");
            chart.Set(null);
            method.Text="";
            copy.IsEnabled=false;
            toCable.IsEnabled=false;
            Notice(message,Ui.Warning);
        }
        private void Notice(string message,Brush ink) {status.Text=message;status.Foreground=ink;status.Visibility=Visibility.Visible;}
        private void Copy()
        {
            var r=Result;
            if(r==null) return;
            var text="계통\t"+CircuitName(r.Phase)+" "+r.Volts+" V\r\n피크 부하\t"+DesignUi.F(r.PeakKw)+" kW"+
                (r.Phase==Circuit.Dc?"":" / "+DesignUi.F(r.PeakKva)+" kVA")+"\r\n설계전류\t"+DesignUi.F(r.DesignAmps)+" A\r\n차단기 후보\t"+
                (r.Breaker==null?"해당 후보 없음":r.Trip+" AT · "+r.Breaker.Model+" · Icu/Ics "+r.Breaker.Icu+"/"+r.Breaker.Ics+" kA")+
                "\r\n단락전류 검토\t"+(r.Phase==Circuit.Dc?"해당 없음":String.IsNullOrWhiteSpace(fault.Text)?"미입력":fault.Text+" kA");
            try {Clipboard.SetText(text);Notice("설계 결과를 복사했습니다.",DesignUi.Mint);}
            catch(System.Runtime.InteropServices.ExternalException) {Notice("클립보드가 사용 중입니다. 다시 복사해 주세요.",Ui.Warning);}
        }
        private void OpenCatalog()
        {try {DesktopLink.Open(new Uri(FeederLoad.Catalog));} catch(PlannerInputException e){Notice(e.Message,Ui.Warning);} }
        private void ReadPresets()
        {
            try {if(File.Exists(presetPath)) saved=CloudJson.Read<List<FeederPreset>>(File.ReadAllText(presetPath))??saved; RefreshList();}
            catch(Exception) {presetReadFailed=true;presetStatus.Text="저장된 조건 파일을 읽을 수 없습니다.";}
        }
        private void RefreshList() { presets.ItemsSource=saved.Select(p=>p.Name).ToArray(); }
        private void SavePreset()
        {
            var name=presetName.Text.Trim();
            if(presetReadFailed || Result==null || name.Length==0) {presetStatus.Text="유효한 계산 조건과 조건 이름을 확인하세요.";return;}
            try {
                var item=new FeederPreset {Name=name,Demand=DesignUi.Read(demand.Entry),Diversity=DesignUi.Read(diversity.Entry),
                    Safety=DesignUi.Read(safety.Entry),Pf=DesignUi.Read(pf.Entry),Supply=system.Selected};
                FeederLoad.Quick(1,false,item.Pf,item.Demand);
                var updated=saved.Where(p=>!String.Equals(p.Name,name,StringComparison.OrdinalIgnoreCase)).Concat(new[]{item}).ToList();
                LocalFile.Write(presetPath,updated);
                saved=updated;
                RefreshList();
                presets.SelectedIndex=saved.Count-1;
                presetStatus.Text=name+" · 계통, 역률, 수용률, 부등률과 안전율을 저장했습니다.";
            } catch(Exception e) {presetStatus.Text="조건을 저장하지 못했습니다. "+e.Message;}
        }
        private void RecallPreset()
        {
            int i=presets.SelectedIndex;
            if(i<0 || i>=saved.Count) {presetStatus.Text="적용할 조건을 선택하세요.";return;}
            var p=saved[i];
            changing=true;
            try {system.Selected=p.Supply;demand.Entry.Text=p.Demand.ToString(CultureInfo.InvariantCulture);pf.Entry.Text=p.Pf.ToString(CultureInfo.InvariantCulture);
                diversity.Entry.Text=p.Diversity.ToString(CultureInfo.InvariantCulture);
                safety.Entry.Text=p.Safety.ToString(CultureInfo.InvariantCulture);
                presetName.Text=p.Name;}finally{changing=false;}Update();presetStatus.Text=p.Name+" 조건을 적용했습니다.";
        }
    }
}
