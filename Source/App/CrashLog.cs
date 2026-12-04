using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace WorkCalendar
{
    // Last line of defence for exceptions nobody caught, most often from an async void handler.
    // UI-thread failures are logged and reported, and the calendar keeps running.
    internal static class CrashLog
    {
        private const long MaxBytes = 512 * 1024;
        private static readonly object gate = new object();
        private static string path;
        private static DateTime lastNotice = DateTime.MinValue;

        internal static void Install(Application app, string directory)
        {
            path = Path.Combine(directory, "crash.log");
            app.DispatcherUnhandledException += OnDispatcherException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTask;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;
        }

        internal static void Uninstall(Application app)
        {
            app.DispatcherUnhandledException -= OnDispatcherException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTask;
            AppDomain.CurrentDomain.UnhandledException -= OnDomainException;
        }

        private static void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            Write("ui", e.Exception);
            e.Handled = true;
            // A failing timer or handler can repeat every tick; show at most one notice a minute.
            var now = DateTime.UtcNow;
            if (now - lastNotice < TimeSpan.FromMinutes(1)) return;
            lastNotice = now;
            MessageBox.Show("예상하지 못한 오류가 발생했지만 CtrlDesk는 계속 실행됩니다.\n" + e.Exception.Message +
                (path == null ? "" : "\n\n자세한 내용: " + path), "CtrlDesk", MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private static void OnUnobservedTask(object sender, UnobservedTaskExceptionEventArgs e)
        {
            Write("task", e.Exception);
            e.SetObserved();
        }

        private static void OnDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            Write(e.IsTerminating ? "fatal" : "thread", e.ExceptionObject as Exception);
        }

        internal static void Write(string source, Exception error)
        {
            if (path == null) return;
            try
            {
                lock (gate)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    var info = new FileInfo(path);
                    if (info.Exists && info.Length > MaxBytes) File.Copy(path, path + ".old", true);
                    var text = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " [" + source + "] " +
                        (error == null ? "(no exception object)" : error.ToString()) + Environment.NewLine + Environment.NewLine;
                    if (info.Exists && info.Length > MaxBytes) File.WriteAllText(path, text, new UTF8Encoding(false));
                    else File.AppendAllText(path, text, new UTF8Encoding(false));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
