using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace WorkCalendar
{
    internal static class NativeMethods
    {
        internal const int ChildWindow = 0x40000000;
        internal const int PopupWindow = unchecked((int)0x80000000);
        internal const int ToolWindow = 0x00000080;
        internal const int ClipSiblings = 0x04000000;
        internal const int ClipChildren = 0x02000000;
        internal const int NoParentNotify = 0x00000004;
        internal const int NoActivate = 0x08000000;
        internal const int HotKeyMessage = 0x0312;

        internal const uint PositionNoActivate = 0x0010;
        internal const uint PositionNoSize = 0x0001;
        internal const uint PositionNoMove = 0x0002;
        internal const uint PositionNoZOrder = 0x0004;
        internal const uint PositionShow = 0x0040;
        internal const uint PositionNoOwnerZOrder = 0x0200;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            internal int X;
            internal int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect : IEquatable<Rect>
        {
            internal int Left;
            internal int Top;
            internal int Right;
            internal int Bottom;

            internal int Width { get { return Right - Left; } }
            internal int Height { get { return Bottom - Top; } }

            public bool Equals(Rect other)
            {
                return Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            internal int Size;
            internal Rect Monitor;
            internal Rect Work;
            internal uint Flags;
        }

        [DllImport("user32.dll")]
        internal static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        internal static extern IntPtr GetFocus();

        [DllImport("user32.dll")]
        internal static extern IntPtr SetFocus(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr window, System.Text.StringBuilder name, int length);

        private static bool DesktopInForeground()
        {
            var front = GetForegroundWindow();
            if (front == IntPtr.Zero) return false;
            if (front == GetShellWindow()) return true;
            var name = new System.Text.StringBuilder(64);
            return GetClassName(front, name, name.Capacity) > 0 && name.ToString() == "WorkerW" &&
                FindWindowEx(front, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;
        }

        internal static void ShowDesktop()
        {
            if (DesktopInForeground()) return;
            object shell = null;
            try
            {
                var type = Type.GetTypeFromProgID("Shell.Application");
                if (type == null) return;
                shell = Activator.CreateInstance(type);
                // An explicit shortcut or tray action must also work when Explorer's tray owns focus.
                // MinimizeAll is idempotent when the desktop is already showing.
                type.InvokeMember("MinimizeAll", BindingFlags.InvokeMethod, null, shell, null);
            }
            catch (COMException) { } // Explorer may be restarting. The desktop surface retries its attachment.
            catch (TargetInvocationException e)
            {
                if (!(e.InnerException is COMException)) throw;
            }
            finally { if (shell != null) Marshal.ReleaseComObject(shell); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string name);

        internal static IntPtr FindDesktopIconView(IntPtr shell)
        {
            var view = VisibleIconView(shell);
            if (view != IntPtr.Zero) return view;
            // Explorer can move the icon view from Progman to a top-level WorkerW.
            uint shellPid;
            if (GetWindowThreadProcessId(shell, out shellPid) == 0) return IntPtr.Zero;
            var worker = IntPtr.Zero;
            while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            {
                uint pid;
                if (GetWindowThreadProcessId(worker, out pid) == 0 || pid != shellPid) continue;
                view = VisibleIconView(worker);
                if (view != IntPtr.Zero) return view;
            }
            return IntPtr.Zero;
        }

        private static IntPtr VisibleIconView(IntPtr host)
        {
            var view = FindWindowEx(host, IntPtr.Zero, "SHELLDLL_DefView", null);
            Rect bounds;
            return view != IntPtr.Zero && IsWindowVisible(view) && GetWindowRect(view, out bounds) &&
                bounds.Width > 0 && bounds.Height > 0 ? view : IntPtr.Zero;
        }

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool AllowSetForegroundWindow(uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindow(IntPtr window, uint relation);

        [DllImport("user32.dll")]
        internal static extern int GetWindowLongW(IntPtr window, int index);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetAncestor(IntPtr window, uint kind);

        [DllImport("user32.dll")]
        internal static extern IntPtr WindowFromPoint(Point point);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetWindowRect(IntPtr window, out Rect rect);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetParent(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);

        [DllImport("user32.dll")]
        internal static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        [DllImport("user32.dll")]
        internal static extern uint GetDpiForWindow(IntPtr window);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(Point point, uint flags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

        [DllImport("user32.dll")]
        internal static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Point point, uint count);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool UnregisterHotKey(IntPtr window, int id);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfoEx
        {
            internal int Size;
            internal Rect Monitor;
            internal Rect Work;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] internal string Device;
        }

        internal sealed class MonitorArea
        {
            internal string Device;
            internal Rect Bounds;
            internal Rect Work;
            internal bool Primary;
        }

        private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr context, ref Rect bounds, IntPtr data);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EnumDisplayMonitors(IntPtr context, IntPtr clip, MonitorEnumProc callback, IntPtr data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetMonitorInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetMonitorInfoEx(IntPtr monitor, ref MonitorInfoEx info);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool GetCursorPos(out Point point);

        private static MonitorArea Describe(IntPtr monitor)
        {
            var info = new MonitorInfoEx { Size = Marshal.SizeOf(typeof(MonitorInfoEx)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfoEx(monitor, ref info)) return null;
            return new MonitorArea { Device = info.Device ?? "", Bounds = info.Monitor, Work = info.Work, Primary = (info.Flags & 1) != 0 };
        }

        // Every connected monitor, left to right then top to bottom, so "모니터 1" is the leftmost.
        internal static System.Collections.Generic.List<MonitorArea> Monitors()
        {
            var found = new System.Collections.Generic.List<MonitorArea>();
            MonitorEnumProc collect = delegate(IntPtr monitor, IntPtr context, ref Rect bounds, IntPtr data)
            {
                var area = Describe(monitor);
                if (area != null) found.Add(area);
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, collect, IntPtr.Zero);
            GC.KeepAlive(collect);
            found.Sort((a, b) => a.Bounds.Left != b.Bounds.Left ? a.Bounds.Left.CompareTo(b.Bounds.Left) : a.Bounds.Top.CompareTo(b.Bounds.Top));
            return found;
        }

        // The monitor under a screen point (physical pixels), or the nearest one.
        internal static MonitorArea MonitorAt(Point point)
        {
            const uint defaultToNearest = 2;
            return Describe(MonitorFromPoint(point, defaultToNearest));
        }

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        internal static uint DpiAt(Point point)
        {
            uint x, y;
            return GetDpiForMonitor(MonitorFromPoint(point,2),0,out x,out y)==0 && x>0 ? x : 96;
        }

        // The chosen monitor's work area; the primary one when it is unplugged or none was chosen.
        internal static bool TryGetWorkArea(string device, out Rect area)
        {
            if (!String.IsNullOrEmpty(device))
                foreach (var monitor in Monitors())
                    if (String.Equals(monitor.Device, device, StringComparison.OrdinalIgnoreCase)) { area = monitor.Work; return true; }
            return TryGetPrimaryWorkArea(out area);
        }

        internal static bool TryGetPrimaryWorkArea(out Rect area)
        {
            const uint defaultToPrimary = 1;
            var monitor = MonitorFromPoint(new Point(), defaultToPrimary);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            var found = GetMonitorInfo(monitor, ref info);
            area = info.Work;
            return found;
        }
    }
}
