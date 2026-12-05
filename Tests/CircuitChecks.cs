using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CtrlDesk;

internal static class CircuitChecks
{
    static int count;
    static void Check(bool v,string label){if(!v)throw new Exception(label);count++;Console.WriteLine("OK "+label);}
    static void Throws(Action f,string label){try{f();}catch(PlannerInputException){Check(true,label);return;}throw new Exception(label);}
    static void Near(decimal a,decimal b,string s){Check(Math.Abs(a-b)<.00001m,s);}
    static void Model(){
        var dc=CircuitCurrents.Solve(Circuit.Dc,CircuitTarget.Amps,CircuitUnit.W,24,0,12,null);
        Check(dc.Amps==.5m && dc.Watts==12m,"DC power to amps");
        Check(CircuitCurrents.Solve(Circuit.SinglePhase,CircuitTarget.Volts,CircuitUnit.W,0,10,1760,.8m).Volts==220,"single phase voltage");
        var supply=CircuitCurrents.Solve(Circuit.ThreePhase,CircuitTarget.Power,CircuitUnit.KVA,380,20,0,null);
        Near(supply.Power(CircuitUnit.KVA),13.163586m,"three phase apparent power");
        Check(supply.Watts==null,"active power requires PF");
        var active=CircuitCurrents.Solve(Circuit.ThreePhase,CircuitTarget.Power,CircuitUnit.KW,380,20,0,.85m);
        Near(CircuitCurrents.Solve(Circuit.ThreePhase,CircuitTarget.Amps,CircuitUnit.KW,380,0,active.Power(CircuitUnit.KW),.85m).Amps,20,"round trip with power factor");
        Throws(()=>CircuitCurrents.Solve(Circuit.ThreePhase,CircuitTarget.Amps,CircuitUnit.W,380,0,100,null),"unknown PF for watts");
        Throws(()=>CircuitCurrents.Solve(Circuit.Dc,CircuitTarget.Volts,CircuitUnit.W,0,0,100,null),"zero denominator");
        var trips=CircuitCurrents.MainTrips;
        Check(CircuitCurrents.DesignCurrent(20,25)==25 && CircuitCurrents.NextTrip(trips,25,null)==25,"standard trip at design current");
        Check(CircuitCurrents.NextTrip(trips,25.0001m,25)==null && CircuitCurrents.NextTrip(trips,130,null)==null,"outside cable or catalog bounds");
        var stock=CircuitCurrents.Stock("6, 3, 1, 1.5, 1");
        Check(stock.Length==4 && CircuitCurrents.NextTrip(stock,1.4m,null)==1.5m,"sort and select stocked ratings");
        Throws(()=>CircuitCurrents.Stock("3, bad, 6"),"reject invalid stock");
        var supplySheet=DcSupplySheet.Examples()[0];
        Check(supplySheet.Rows.Count==3 && supplySheet.Rows.Sum(r=>r.Current())==.6m && supplySheet.Rows.Count(r=>!r.Current().HasValue)==1,"known branch subtotal and missing loads");
    }
    static IEnumerable<T> All<T>(DependencyObject root) where T:DependencyObject{
        if(root is T)yield return (T)root;
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(root);i++)
            foreach(var child in All<T>(VisualTreeHelper.GetChild(root,i)))yield return child;
    }
    static T Named<T>(DependencyObject p,string n) where T:DependencyObject {return All<T>(p).First(x=>AutomationProperties.GetName(x)==n);}
    static void Idle(){Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(()=>{}));}
    static void Pick(Window w,string name){All<RadioButton>(w).First(x=>Equals(x.Content,name)).IsChecked=true;Idle();}
    static Button Btn(Window w,string n){return All<Button>(w).First(x=>Equals(x.Content,n));}
    static void Click(Window w,string n){var b=Btn(w,n);if(!b.IsEnabled)throw new Exception("disabled "+n);b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Idle();}
    static bool Has(Window w,string n){return All<TextBlock>(w).Any(t=>t.Text.Contains(n));}
    static void Tab(Window w,string n){var c=(TabControl)w.Content;c.SelectedItem=c.Items.OfType<TabItem>().Single(i=>i.Header.ToString()==n);Idle();}
    static CalculatorWindow Open(string p){var w=new CalculatorWindow(p){ShowActivated=false,ShowInTaskbar=false,Left=-4500,Top=25,WindowStartupLocation=WindowStartupLocation.Manual};w.Show();Idle();return w;}
    static void UiTest(string dir){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        string p=Path.Combine(dir,Guid.NewGuid().ToString("N")+".json");
        var w=Open(p);
        try {
            Check(Named<TextBlock>(w,"환산 결과").Text=="0.5 A","24 V DC example");
            Pick(w,"전력 W / VA");
            Check(Named<TextBlock>(w,"환산 결과").Text=="12 W","reverse DC power");
            Pick(w,"전압 V");
            Check(Named<TextBlock>(w,"환산 결과").Text=="24 V","reverse DC voltage");
            Click(w,"3상 AC 연습");
            Check(Named<TextBlock>(w,"환산 결과").Text=="13.1636 kVA","three phase input");
            Named<TextBox>(w,"실제 역률").Text=".85";
            Idle();
            Click(w,"전압강하 검증");
            Check(DesignUi.Read(Named<TextBox>(w,"설계전류 A"))==20 && DesignUi.Read(Named<TextBox>(w,"회로 전압 V"))==380,"carry feeder conditions to voltage drop");
            Tab(w,"회로 전류");
            Click(w,"인입 전류 → 메인 차단기");
            Check(Named<TextBlock>(w,"메인 AT 후보").Text=="25 A","open breaker selection");
            Named<TextBox>(w,"허용 상한 전류").Text="24";
            Idle();
            Check(Named<TextBlock>(w,"메인 AT 후보").Text=="후보 없음","exclude breaker above cable limit");
            Pick(w,"A · W · V 환산");
            Click(w,"서보 부하 → 제조사 정격표");
            Check(Has(w,"MR-J4-200B"),"open servo catalog");
            Click(w,"서보 입력 소계를 메인으로");
            Check(DesignUi.Read(Named<TextBox>(w,"기준 선전류"))==10.5m && Named<TextBlock>(w,"메인 AT 후보").Text=="—","transfer only known axis current");
            Pick(w,"A · W · V 환산");
            Click(w,"24 V 전원 → 분기 전류");
            Check(Has(w,"소비값 입력 2 / 3") && Has(w,"0.6 A"),"DC branches show missing consumption");
            Named<TextBox>(w,"PLC 소비값").Text="24";
            Idle();
            Named<ComboBox>(w,"PLC 소비 단위").SelectedIndex=1;
            Idle();
            Check(Named<TextBox>(w,"PLC 소비값").Text=="1","convert branch input to amps");
            Named<ComboBox>(w,"24 V 전원 선택").SelectedIndex=1;
            Idle();
            Click(w,"+ 분기 추가");
            Check(All<TextBox>(w).Count(x=>AutomationProperties.GetName(x)=="분기 이름")==4,"add an editable branch");
            Pick(w,"모터 → 서보");
            w.Close();
            w=Open(p);
            Pick(w,"24 V · CP");
            Check(Named<TextBox>(w,"PLC 소비값").Text=="1" && Has(w,"1.1 A"),"persist worksheet across restart");
            w.Width=w.MinWidth;
            w.Height=450;
            Idle();
            Check(All<ScrollViewer>(w).First().ScrollableHeight>0,"small window scrolls");
            w.FromDesktop(new FeederScenario{Rating=10,Pf=.85m,Demand=100,Diversity=1,Safety=1.25m,Supply=0,Length=12,DropLimit=3});
            Idle();
            Check(((TabItem)((TabControl)w.Content).SelectedItem).Header.ToString()=="부하 산정","desktop quick action still opens feeder");
        } finally {w.Close();
        app.Shutdown();
        if(File.Exists(p))File.Delete(p);}
    }
    [STAThread]static int Main(string[] args){try{Model();UiTest(args[0]);Console.WriteLine(count+" circuit checks passed");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
