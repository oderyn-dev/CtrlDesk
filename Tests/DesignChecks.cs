using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CtrlDesk;
class DesignChecks
{
 static int count;
 static void Check(bool v,string label){if(!v)throw new Exception(label); count++;Console.WriteLine("OK "+label);}
 static void Close(decimal a,decimal b,decimal epsilon,string caption){Check(Math.Abs(a-b)<=epsilon,caption);}
 static FeederResult Fast(decimal n,bool kva,decimal pf=0.85m,int phase=0,decimal? fault=null)
 {return FeederLoad.Design(FeederLoad.Quick(n,kva,pf,80),1.2m,1.25m,phase,fault);}
 static void Model()
 {
  var a=Fast(100,false);
  var b=Fast(100,true);
  Close(a.PeakKw,66.6667m,.0001m,"kW after demand and diversity");
  Close(a.PeakKva,78.43137m,.00001m,"kVA conversion");
  Close(a.DesignAmps,148.9567m,.01m,"three-phase 100 kW");
  Check(a.Trip==150 && a.Breaker.Model=="NF250-SV","catalog candidate 150AT");
  Close(b.DesignAmps,126.6119m,.01m,"100 kVA no second PF division");
  Check(Fast(100,true,.5m).DesignAmps==b.DesignAmps,"PF independence in kVA mode");
  Check(Fast(100,false,.85m,0,50).Breaker.Model=="NF250-HV" && Fast(100,false,.85m,0,80).Breaker==null,"fault current filter respects trip rating");
  var exact=FeederLoad.Design(FeederLoad.Quick(33m,true,1,100),1,1,2,null);
  var above=FeederLoad.Design(FeederLoad.Quick(33.000001m,true,1,100),1,1,2,null);
  Check(exact.Trip==150 && above.Trip==160,"choose by unrounded trip current, including exact boundary");
  Check(Fast(0,true).Breaker==null && Fast(6000,false).Breaker==null,"zero and out-of-catalog loads");
  var dc=FeederLoad.Design(FeederLoad.Quick(.48m,false,1,100),1,1,3,null);
  Check(dc.DesignAmps==20 && dc.Breaker==null,"24 V DC, no AC breaker suggestion");
  var rows=new[]{new EquipmentLoad{Name="motor",Basis=PowerBasis.OutputKw,Rating=9,Quantity=2,PowerFactor=.8m,Efficiency=90,Demand=50},
   new EquipmentLoad{Name="heater",Rating=10,Quantity=1,PowerFactor=1,Efficiency=100,Demand=100}};
  var mix=FeederLoad.Design(FeederLoad.Equipment(rows),1,1,1,null);
  Close(mix.PeakKw,20,.0001m,"row efficiency, quantity and demand exactly once");
  Close(mix.PeakKva,21.36001m,.0001m,"mixed PF via real and reactive sum");
  var input=new DropInputs{Cable=DropCable.Hookup,Circuit=Circuit.Dc,Volts=24,Amps=2,Length=10,Limit=3,ConductorTemp=70,Derating=1,Ambient=30,PowerFactor=1,Reactance=.08m,Cores=4,Route=CableRoute.B2};
  var opts=input.Options();
  var d=VoltageDrop.Check(input,opts,-1);
  Close(d.Start.DropVolts,2.75195m,.000001m,"DC round-trip with actual ONAMBA R20 and hot copper");
  Check(d.Choice.Wire.Size=="16 AWG" && d.Choice.Wire.AlternateSize=="1.31 SQ","skip multiple wire sizes to pass");
  input.Limit=d.Choice.Percent;
  Check(VoltageDrop.Check(input,opts,3).Choice.Wire.Size=="16 AWG","inclusive voltage threshold");
  input.Limit-=.0000001m;
  Check(VoltageDrop.Check(input,opts,3).Choice.Wire.Size=="14 AWG","use unrounded voltage drop");
  input.Limit=5;
  Check(VoltageDrop.Check(input,opts,5).Choice.Wire.Size=="12 AWG","never downsize manually selected conductor");
  input.Length=2000;
  Check(VoltageDrop.Check(input,opts,0).Choice==null,"no choice beyond cable catalog");
  input.Length=10;
  input.Cable=DropCable.Multicore;
  input.Volts=220;
  input.Limit=5;
  input.ConductorTemp=70;
  var multi=VoltageDrop.Check(input,input.Options(),0);
  Check(!multi.Start.MeetsVoltage && multi.Choice.Wire.Size.Contains("0.5 SQ"),"multicore product voltage and core count");
  input.Cable=DropCable.Metric;
  input.Circuit=Circuit.ThreePhase;
  input.PowerFactor=.8m;
  input.Amps=100;
  input.Length=50;
  input.Volts=400;
  input.Ambient=40;
  input.ConductorTemp=70;
  var scan=VoltageDrop.Check(input,input.Options(),9);
  Close(scan.Start.DropVolts,5.007m,.01m,"3-phase hot resistance plus reactance");
  Check(!scan.Start.MeetsCurrent && scan.Choice.Wire.Size=="50 SQ","ampacity also checked");
  input.ProtectionAmps=125;
  Check(VoltageDrop.Check(input,input.Options(),9).Choice.Wire.Size=="70 SQ","optional trip also protects cable");
  input.Circuit=Circuit.SinglePhase;
  var single=VoltageDrop.Check(input,input.Options(),9);
  Close(single.Start.DropVolts/scan.Start.DropVolts,2/FeederLoad.RootThree,.0000001m,"single phase path vs three phase");
 }
 static IEnumerable<T> All<T>(DependencyObject p) where T:DependencyObject
 {if(p is T) yield return (T)p;for(int i=0;i<VisualTreeHelper.GetChildrenCount(p);i++)foreach(var child in All<T>(VisualTreeHelper.GetChild(p,i)))yield return child;}
 static T Named<T>(DependencyObject p,string n) where T:DependencyObject {return All<T>(p).First(x=>AutomationProperties.GetName(x)==n);}
 static void Click(DependencyObject p,string label){All<Button>(p).First(x=>String.Equals(x.Content,label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Idle();}
 static void Pick(DependencyObject p,string label){All<RadioButton>(p).First(x=>String.Equals(x.Content,label)).IsChecked=true;Idle();}
 static void Idle(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));}
 static void Capture(Window w,string file){
  var root=(FrameworkElement)w.Content;
  root.UpdateLayout();
  var img=new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth),(int)Math.Ceiling(root.ActualHeight),96,96,PixelFormats.Pbgra32);
  img.Render(root);
  var encoder=new PngBitmapEncoder();
  encoder.Frames.Add(BitmapFrame.Create(img));
  using(var f=File.Create(file))encoder.Save(f);
 }
 static void UiCheck(string dir)
 {
  var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
  var w=new CalculatorWindow{ShowInTaskbar=false,ShowActivated=false,Left=-5000,Top=20,WindowStartupLocation=WindowStartupLocation.Manual};
  w.Show();
  Idle();
  var tabs=(TabControl)w.Content;
  tabs.SelectedItem=tabs.Items.Cast<TabItem>().First(t=>Equals(t.Header,"부하 산정"));
  Idle();
  var dashboard=All<LoadDashboard>(w).Single();
  Check(((TabItem)tabs.SelectedItem).Header.ToString()=="부하 산정" && dashboard.Result.Trip==150,"actual calculator opens to a populated interactive dashboard");
  Capture(w,Path.Combine(dir,"load-dashboard.png"));
  var slider=Named<Slider>(w,"수용률 슬라이더");
  slider.Value=50;
  Idle();
  Check(Named<TextBox>(w,"수용률").Text=="50","slider updates value box");
  Named<TextBox>(w,"수용률").Text="80";
  Pick(w,"kVA");
  Check(dashboard.Result.DesignAmps>126 && dashboard.Result.DesignAmps<127,"unit toggle");
  Named<TextBox>(w,"설비 합계").Text="";
  Check(dashboard.Result==null,"empty input clears stale result");
  Named<TextBox>(w,"설비 합계").Text="100";
  Pick(w,"kW");
  Pick(w,"부하별");
  Check(dashboard.Result.PeakKw>0 && All<TextBox>(w).Count(x=>x.IsVisible&&AutomationProperties.GetName(x)=="부하 정격")==3,"three editable load types");
  Click(w,"+ 조명");
  Check(All<TextBox>(w).Count(x=>x.IsVisible&&AutomationProperties.GetName(x)=="부하 정격")==4,"add an actual load");
  Pick(w,"총용량");
  Click(w,"전압강하 · 케이블 검증  →");
  var drop=All<VoltageDropPanel>(w).Single();
  Check(((TabItem)tabs.SelectedItem).Header.ToString()=="전압강하" && Named<TextBox>(w,"회로 전압 V").Text=="380" &&
    Named<TextBox>(w,"설계전류 A").ToolTip.ToString().Contains(dashboard.Result.DesignAmps.ToString()) && Named<TextBox>(w,"설계전류 A").Text.Length<10 && DesignUi.Read(Named<TextBox>(w,"보호기 정격 A"))==150,"single action transfers full precision current, phase, PF and trip");
  Check(drop.Result.Choice.Wire.Size=="95 SQ","feeder to cable consistent with table");
  Capture(w,Path.Combine(dir,"feeder-cable.png"));
  tabs.SelectedIndex=1;
  Idle();
  w.Width=w.MinWidth;
  w.Height=460;
  Idle();
  Check(All<ScrollViewer>(w).First().ScrollableHeight>0,"small window scrolls");
  foreach(TabItem tab in tabs.Items){tabs.SelectedItem=tab;Idle();Check(((ScrollViewer)tab.Content).IsVisible,"reachable "+tab.Header);}
  w.Close();
  var v=new Window{Content=new VoltageDropPanel(),Width=705,Height=700,Background=DesignUi.Back,ShowInTaskbar=false,ShowActivated=false,Left=-5000};
  v.Show();
  Idle();
  Capture(v,Path.Combine(dir,"drop-dashboard.png"));
  v.Close();
  var tmp=Path.Combine(Path.GetTempPath(),"haru-design-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(tmp);
  var preset=Path.Combine(tmp,"presets.json");
  var custom=new LoadDashboard(r=>{},preset);
  var pwin=new Window{Content=custom,Width=705,Height=800,ShowActivated=false,ShowInTaskbar=false,Left=-5000};
  pwin.Show();
  Idle();
  All<Expander>(custom).First().IsExpanded=true;
  Idle();
  Named<TextBox>(custom,"조건 이름").Text="A design";
  Named<TextBox>(custom,"안전율").Text="1.42";
  Click(custom,"현재 조건 저장");
  Check(File.Exists(preset),"custom criteria saved locally only on request");
  pwin.Close();
  custom=new LoadDashboard(r=>{},preset);
  pwin=new Window{Content=custom,Width=705,Height=800,ShowActivated=false,ShowInTaskbar=false,Left=-5000};
  pwin.Show();
  Idle();
  All<Expander>(custom).First().IsExpanded=true;
  Idle();
  Named<ComboBox>(custom,"저장한 조건").SelectedIndex=0;
  Click(custom,"선택한 조건 적용");
  Check(DesignUi.Read(Named<TextBox>(custom,"안전율"))==1.42m,"saved criteria survive reopening");
  pwin.Close();
  var pp=Path.Combine(tmp,"planner.json");
  var planner=new PlannerStore(pp);
  var prefs=new DesktopPreferences(Path.Combine(tmp,"layout.json"));
  FeederScenario captured=null;
  var field=new FieldTools(planner,t=>captured=t,prefs);
  var fw=new Window{Content=new ScrollViewer{Content=field},Width=255,Height=730,Left=-5000,ShowInTaskbar=false,ShowActivated=false};
  fw.Show();
  Idle();
  All<Expander>(field).First().IsExpanded=true;
  Idle();
  Click(field,"상세 계산");
  Check(captured!=null && captured.Rating==10 && captured.Length==10,"native desktop compact calculator transfers session");
  var picker=Named<ComboBox>(field,"전장 퀵 도구 선택");
  picker.SelectedIndex=1;
  Idle();
  Named<TextBox>(field,"퀵 전선 규격").Text="16";
  Check(All<TextBlock>(field).Any(x=>x.Text.Contains("1.31 SQ")),"sidebar wire converter");
  picker.SelectedIndex=2;
  Idle();
  Click(field,"오늘 할 일에 추가");
  Click(field,"오늘 할 일에 추가");
  Check(planner.Tasks.Length==4&&planner.Tasks.All(x=>x.Due==DateTime.Today),"today checklist idempotent");
  Check(!FieldPlan.IsWorkday(new DateTime(2027,2,6),2) && FieldPlan.IsWorkday(new DateTime(2026,8,22),2) && !FieldPlan.IsWorkday(new DateTime(2026,8,22),0) && !FieldPlan.IsWorkday(new DateTime(2026,8,31),2),"dual clocks keep Tet and Vietnam exchanged working days");
  fw.Close();
  app.Shutdown();
 }
 [STAThread]static int Main(string[] args){try{Model();if(args.Length>0)UiCheck(args[0]);Console.WriteLine(count+" checks passed");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
