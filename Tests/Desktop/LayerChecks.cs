using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using CtrlDesk;
using MediaColor = System.Windows.Media.Color;
using PixelColor = System.Drawing.Color;

class LayerChecks
{
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder s,int len);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder s,int len);
    [DllImport("user32.dll")] static extern int GetWindowLongW(IntPtr h,int index);
    [DllImport("user32.dll")] static extern int SetWindowLongW(IntPtr h,int index,int value);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmFlush();
    static string Name(IntPtr h,bool title=false){var s=new StringBuilder(200);if(title)GetWindowText(h,s,200);else GetClassName(h,s,200);return s.ToString();}
    static void Wait(int ms){var f=new DispatcherFrame();var t=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};t.Tick+=delegate{t.Stop();f.Continue=false;};t.Start();Dispatcher.PushFrame(f);DwmFlush();}
    static IntPtr shell,def,icons;
    static void Init() {
        shell=NativeMethods.GetShellWindow();
        def=NativeMethods.FindWindowEx(shell,IntPtr.Zero,"SHELLDLL_DefView",null);
        if(def==IntPtr.Zero) {
            IntPtr worker=IntPtr.Zero;
            while((worker=NativeMethods.FindWindowEx(IntPtr.Zero,worker,"WorkerW",null))!=IntPtr.Zero){
                def=NativeMethods.FindWindowEx(worker,IntPtr.Zero,"SHELLDLL_DefView",null);
                if(def!=IntPtr.Zero)break;
            }
        }
        icons=NativeMethods.FindWindowEx(def,IntPtr.Zero,"SysListView32",null);
    }
    static IntPtr AboveDesktop(IntPtr w) {
        var above=NativeMethods.GetWindow(shell,3);
        return above==w? NativeMethods.GetWindow(w,3):above;
    }
    static void Probe(string name,IntPtr parent,bool popup,bool pixel,bool redirect,int row) {
        if(parent==IntPtr.Zero && !popup)return;
        int x=218,y=92+65*row;
        var target=new HwndSourceParameters("Haru layered test "+name,88,48) {
          ParentWindow=parent,WindowStyle=(popup?unchecked((int)0x80000000):NativeMethods.ChildWindow)|NativeMethods.ClipSiblings|NativeMethods.ClipChildren,
          ExtendedWindowStyle=NativeMethods.NoActivate|(popup?0x80:NativeMethods.NoParentNotify),UsesPerPixelTransparency=pixel,TreatAsInputRoot=true };
        using(var source=new HwndSource(target)){
            source.CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
            var fill=MediaColor.FromRgb(218,66,179);
            source.RootVisual=new Border{Background=new SolidColorBrush(fill),Child=new TextBlock{Text="표시",Foreground=System.Windows.Media.Brushes.White}};
            if(redirect){SetWindowLongW(source.Handle,-20,GetWindowLongW(source.Handle,-20)|0x80000);SetLayeredWindowAttributes(source.Handle,0,255,2);}
            var pt=new NativeMethods.Point{X=x,Y=y};
            if(!popup)NativeMethods.MapWindowPoints(IntPtr.Zero,parent,ref pt,1);
            var order=popup?AboveDesktop(source.Handle):IntPtr.Zero;
            NativeMethods.SetWindowPos(source.Handle,order,pt.X,pt.Y,88,48,NativeMethods.PositionNoActivate|NativeMethods.PositionShow|NativeMethods.PositionNoOwnerZOrder);
            Wait(255);
            using(var b=new Bitmap(6,6)){using(var g=Graphics.FromImage(b))g.CopyFromScreen(x+63,y+32,0,0,b.Size);
              var c=b.GetPixel(2,2);
              var good=Math.Abs(c.R-218)+Math.Abs(c.G-66)+Math.Abs(c.B-179)<18;
              var hit=NativeMethods.WindowFromPoint(new NativeMethods.Point{X=x+65,Y=y+34});
              Console.WriteLine("{0,-25} painted={1,-5} sample={2:X2}{3:X2}{4:X2} hittable={5,-5} root={6} foreground={7}",
                name,good,c.R,c.G,c.B,hit==source.Handle,Name(NativeMethods.GetAncestor(source.Handle,2)),Name(GetForegroundWindow()));}
            source.RootVisual=null;
        }
    }
    static string[] BoardMarkers={"WorkCalendar Desktop","하루결 바탕화면"};
    static IntPtr BoardWindow() {
        foreach(var host in new[]{shell,def,icons,IntPtr.Zero})
          foreach(var name in BoardMarkers){var w=NativeMethods.FindWindowEx(host,IntPtr.Zero,null,name);if(w!=IntPtr.Zero)return w;}
        return IntPtr.Zero;
    }
    static int Capture(string name,bool assertPainted){
        var h=BoardWindow();
        if(h==IntPtr.Zero){Console.WriteLine("board not found");return 2;}
        NativeMethods.Rect r;
        NativeMethods.GetWindowRect(h,out r);
        var front=GetForegroundWindow();
        var center=NativeMethods.WindowFromPoint(new NativeMethods.Point{X=r.Left+r.Width/2,Y=r.Top+r.Height/3});
        Console.WriteLine("geometry {0},{1} {2}x{3} WindowFromPoint={4}, foreground={5}, root={6}",r.Left,r.Top,r.Width,r.Height,Name(center),Name(front),Name(NativeMethods.GetAncestor(h,2)));
        var root=NativeMethods.GetAncestor(center,2);
        if(root!=shell && root!=h && Name(root)!="WorkerW"){Console.WriteLine("board covered by an app, skip screen capture");return 3;}
        foreach(var xx in new[]{.12,.52,.94})foreach(var yy in new[]{.045,.34,.73,.94}) {
            var hit=NativeMethods.WindowFromPoint(new NativeMethods.Point{X=r.Left+(int)(r.Width*xx),Y=r.Top+(int)(r.Height*yy)});
            if(hit!=h && NativeMethods.GetAncestor(hit,2)!=shell && Name(NativeMethods.GetAncestor(hit,2))!="WorkerW"){
                Console.WriteLine("Another window covers part of the dashboard. No image saved.");
                return 3;
            }
        }
        DwmFlush();
        using(var b=new Bitmap(r.Width,r.Height)){
            using(var g=Graphics.FromImage(b))g.CopyFromScreen(r.Left,r.Top,0,0,b.Size);
            var histogram=new Dictionary<int,int>();
            int count=0,palette=0,cal=0,calPaint=0,tasks=0,taskPaint=0;
            for(int y=4;y<b.Height-4;y+=3)for(int x=6;x<b.Width-6;x+=3){
                var c=b.GetPixel(x,y);
                var k=(c.R/16<<8)|(c.G/16<<4)|(c.B/16);
                histogram[k]=histogram.ContainsKey(k)?histogram[k]+1:1;
                var panelColor=c.B>=c.R+13 && c.G>=c.R+5 && c.R<100 && c.B<155;
                if(panelColor)palette++;
                if(x<b.Width/2){cal++;if(panelColor)calPaint++;}
                if(x>b.Width-145){tasks++;if(panelColor)taskPaint++;}
                count++;
            }
            Console.WriteLine("blue-slate fraction {0:F3}; frequent colors {1}",(double)palette/count,
                  String.Join(" ",histogram.OrderByDescending(k=>k.Value).Take(6).Select(k=>k.Key.ToString("X3")+"="+(100*k.Value/count)+"%")));
            Console.WriteLine("calendar panel pixels {0:P1}, task panel pixels {1:P1}",(double)calPaint/cal,(double)taskPaint/tasks);
            if(assertPainted && (calPaint<.55*cal || taskPaint<.55*tasks))return 5;
            if(!String.IsNullOrEmpty(name)) b.Save(name,ImageFormat.Png);
        }
        return 0;
    }
    [STAThread] static int Main(string[] a){
        Init();
        Console.WriteLine("Progman={0} DefView={1} icons={2}",shell,def,icons);
        if(a.Length>0 && (a[0]=="capture" || a[0]=="assert-painted"))return Capture(a.Length>1?a[1]:null,a[0]=="assert-painted");
        var desktop=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Probe("Progman per-pixel",shell,false,true,false,0);
        Probe("Progman opaque",shell,false,false,false,1);
        Probe("Progman redirected",shell,false,false,true,2);
        Probe("DefView per-pixel",def,false,true,false,3);
        Probe("DefView opaque",def,false,false,false,4);
        Probe("DefView redirected",def,false,false,true,5);
        Probe("Listview per-pixel",icons,false,true,false,6);
        Probe("Listview opaque",icons,false,false,false,7);
        Probe("Progman-owned popup",shell,true,true,false,8);
        Probe("Unowned tool popup",IntPtr.Zero,true,true,false,9);
        desktop.Shutdown();
        return 0;
    }
}
