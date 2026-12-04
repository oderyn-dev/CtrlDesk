using System;
using System.Collections.Generic;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal static class WindowProbe
{
    internal static IEnumerable<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T) yield return (T)root;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            foreach (var child in All<T>(VisualTreeHelper.GetChild(root, i))) yield return child;
    }

    internal static T Named<T>(DependencyObject root, string name) where T : UIElement
    {
        return All<T>(root).First(c => c.IsVisible && AutomationProperties.GetName(c) == name);
    }

    internal static void Click(DependencyObject root, string name)
    {
        var button = All<Button>(root).First(b => b.IsVisible && (Equals(b.Content, name) || AutomationProperties.GetName(b) == name));
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Idle();
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent,IntPtr after,string cls,string name);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr handle,StringBuilder text,int length);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr handle,out int pid);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr handle,uint command);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr handle,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr handle,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr handle);

    // Interact only with the native message box owned by this synthetic editor in this process.
    internal static string ClickDelete(Window window, bool yes, out bool cancelDefault)
    {
        Isolate(window);
        var owner = new WindowInteropHelper(window).Handle;
        var title = window.Title;
        var process = Process.GetCurrentProcess().Id;
        bool defaultsToNo = false;
        var answer = Task.Run(delegate {
            var watch = Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 8000)
            {
                var popup = IntPtr.Zero;
                while ((popup=FindWindowEx(IntPtr.Zero,popup,"#32770",title))!=IntPtr.Zero)
                {
                    int pid; GetWindowThreadProcessId(popup,out pid);
                    if (pid != process || GetWindow(popup,4) != owner || !IsWindowVisible(popup)) continue;
                    var words = new StringBuilder(); var control = IntPtr.Zero;
                    while ((control=FindWindowEx(popup,control,"Static",null))!=IntPtr.Zero)
                    {
                        var text = new StringBuilder(2048); GetWindowText(control,text,text.Capacity); words.Append(text);
                    }
                    long defaultButton = SendMessage(popup,0x0400,IntPtr.Zero,IntPtr.Zero).ToInt64();
                    // Native dialogs register their child text and default button after creating the window handle.
                    if (words.Length == 0 || ((defaultButton >> 16) & 0xffff) != 0x534b) continue;
                    defaultsToNo = (defaultButton & 0xffff) == 7;
                    if (PostMessage(popup,0x111,(IntPtr)(yes?6:7),IntPtr.Zero)) return words.ToString();
                }
                Thread.Sleep(15);
            }
            Console.Error.WriteLine("Timed out waiting for the synthetic editor confirmation."); Environment.Exit(1);
            return "";
        });
        Click(window,"삭제");
        var question = answer.Result;
        cancelDefault = defaultsToNo;
        return question;
    }

    internal static void Idle()
    {
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => {}));
    }

    internal static void Isolate(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = -4800;
        window.Top = 20;
        window.ShowInTaskbar = false;
        window.ShowActivated = false;
    }

    internal static void Snap(Window window, string directory, string name)
    {
        Idle();
        var root = (FrameworkElement)window.Content;
        root.UpdateLayout();
        var surface = (FrameworkElement)VisualTreeHelper.GetParent(root);
        int width = (int)Math.Ceiling(surface.ActualWidth), height = (int)Math.Ceiling(surface.ActualHeight);
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var bounds = new Rect(0, 0, width, height);
            context.DrawRectangle(window.Background, null, bounds);
            context.DrawRectangle(new VisualBrush(surface) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.Absolute, Viewbox = bounds }, null, bounds);
        }
        bitmap.Render(drawing);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(directory);
        using (var file = File.Create(Path.Combine(directory, name + ".png"))) png.Save(file);
        Console.WriteLine("Opened " + name + " at " + width + " x " + height);
    }

    internal static bool InClientArea(Window window, FrameworkElement control)
    {
        var root = (FrameworkElement)window.Content;
        var pt = control.TranslatePoint(new Point(0, 0), root);
        return control.IsVisible && pt.X >= -1 && pt.Y >= -1 && pt.X + control.ActualWidth <= root.ActualWidth + 1 &&
            pt.Y + control.ActualHeight <= root.ActualHeight + 1;
    }
}
