using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
