using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace CtrlDesk
{
    internal sealed class DesktopSurface : IDisposable
    {
        private readonly DashboardView view;
        private readonly DesktopPreferences preferences;
        private readonly DispatcherTimer checkTimer;
        private HwndSource surface;
        private IntPtr parent;
        private bool desktopOwnedPopup;
        private NativeMethods.Rect lastArea;
        private uint lastDpi;
        private DesktopSize lastSize;

        internal DesktopSurface(DashboardView view, DesktopPreferences preferences)
        {
            this.view = view;
            this.preferences = preferences;
            checkTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(900)
            };
            checkTimer.Tick += delegate { Refresh(); };
            preferences.Changed += OnPreferenceChanged;
            Microsoft.Win32.SystemEvents.TimeChanged += OnClockChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnRegionChanged;
        }

        internal void Start()
        {
            Refresh();
            checkTimer.Start();
        }

        internal void Reveal()
        {
            if (preferences.Size.MiniMode)
            {
                var expanded=preferences.Size.Copy();
                expanded.MiniMode=false;
                preferences.Apply(expanded);
                preferences.Save();
            }
            if (NativeMethods.GetShellWindow() != IntPtr.Zero) NativeMethods.ShowDesktop();
            view.ShowOverview();
            Refresh();
            view.InvalidateVisual();
            view.FocusCalendar();
        }

        private void Refresh()
        {
            view.UpdateToday();
            var shell = NativeMethods.GetShellWindow();
            if (shell == IntPtr.Zero || !NativeMethods.IsWindow(shell))
            {
                CloseSurface();
                return;
            }

            // On raised-desktop Windows builds, a direct child of Progman can be
            // hit-testable while none of its pixels reach the monitor. The icon view is composed.
            var iconView = NativeMethods.FindDesktopIconView(shell);
            var popup = iconView == IntPtr.Zero;
            var host = popup ? shell : iconView;
            var previousContext = NativeMethods.SetThreadDpiAwarenessContext(NativeMethods.GetWindowDpiAwarenessContext(host));
            try
            {
                UpdateSurface(host, popup);
            }
            catch (Win32Exception e)
            {
                // Explorer may have replaced the host between discovery and CreateWindowEx.
                if (e.NativeErrorCode != 1400 && NativeMethods.IsWindow(host)) throw;
                CloseSurface();
            }
            finally
            {
                if (previousContext != IntPtr.Zero)
                    NativeMethods.SetThreadDpiAwarenessContext(previousContext);
            }
        }

        private void UpdateSurface(IntPtr host, bool popup)
        {
            NativeMethods.Rect area;
            if (!NativeMethods.TryGetWorkArea(preferences.Size.Monitor, out area))
                return;

            if (surface == null || surface.IsDisposed || !NativeMethods.IsWindow(surface.Handle) || host != parent ||
                desktopOwnedPopup != popup || NativeMethods.GetParent(surface.Handle) != host)
            {
                CreateSurface(host, popup);
            }

            var currentSize = preferences.Size;
            var sameLayout = lastSize != null && lastSize.Width == currentSize.Width &&
                lastSize.Height == currentSize.Height && lastSize.MiniMode == currentSize.MiniMode && lastSize.Position == currentSize.Position &&
                lastSize.Monitor == currentSize.Monitor && lastSize.FreePosition == currentSize.FreePosition &&
                lastSize.Left == currentSize.Left && lastSize.Top == currentSize.Top;
            var dpi = Math.Max(96u, NativeMethods.GetDpiForWindow(surface.Handle));
            var window = surface.Handle;
            var adjacent = NativeMethods.GetWindow(host, popup ? 3u : 5u); // GW_HWNDPREV or GW_CHILD
            var ordered = adjacent == window;
            var flags = NativeMethods.PositionNoActivate | NativeMethods.PositionShow | NativeMethods.PositionNoOwnerZOrder;
            if (ordered) flags |= NativeMethods.PositionNoZOrder;
            // A tool surface owned by Explorer belongs immediately above the desktop, below other apps.
            var insertAfter = popup && !ordered ? adjacent : IntPtr.Zero;
            if (popup && !ordered && (insertAfter == IntPtr.Zero || (NativeMethods.GetWindowLongW(insertAfter, -20) & 8) != 0))
                insertAfter = new IntPtr(-2); // HWND_NOTOPMOST
            if (dpi == lastDpi && area.Equals(lastArea) && sameLayout)
            {
                if (!ordered || !NativeMethods.IsWindowVisible(window))
                    NativeMethods.SetWindowPos(window, insertAfter, 0, 0, 0, 0, flags | NativeMethods.PositionNoSize | NativeMethods.PositionNoMove);
                return;
            }

            var scale = dpi / 96.0;
            var dashboard = DesktopLayout.Dashboard(new Rect(area.Left / scale, area.Top / scale,
                area.Width / scale, area.Height / scale), preferences.Size);
            var width = Math.Max(1, (int)Math.Round(dashboard.Width * scale));
            var height = Math.Max(1, (int)Math.Round(dashboard.Height * scale));
            var location = new NativeMethods.Point
            {
                X = (int)Math.Round(dashboard.Left * scale), Y = (int)Math.Round(dashboard.Top * scale)
            };
            if (!popup) NativeMethods.MapWindowPoints(IntPtr.Zero, host, ref location, 1);
            var positioned = NativeMethods.SetWindowPos(window, insertAfter, location.X, location.Y, width, height, flags);
            if (positioned)
            {
                lastArea = area;
                lastDpi = dpi;
                lastSize = preferences.Size;
                view.InvalidateVisual();
            }
        }

        private void CreateSurface(IntPtr host, bool popup)
        {
            CloseSurface();
            var options = new HwndSourceParameters("WorkCalendar Desktop", 760, 500)
            {
                ParentWindow = host,
                WindowStyle = (popup ? NativeMethods.PopupWindow : NativeMethods.ChildWindow) | NativeMethods.ClipSiblings | NativeMethods.ClipChildren,
                ExtendedWindowStyle = NativeMethods.NoActivate | (popup ? NativeMethods.ToolWindow : NativeMethods.NoParentNotify),
                UsesPerPixelTransparency = true,
                TreatAsInputRoot = true
            };
            surface = new HwndSource(options);
            surface.CompositionTarget.RenderMode = RenderMode.SoftwareOnly;
            surface.RootVisual = view;
            parent = host;
            desktopOwnedPopup = popup;
            lastDpi = 0;
        }

        private void OnPreferenceChanged(object sender, EventArgs args) { Refresh(); }

        private void CloseSurface()
        {
            if (surface == null)
                return;
            if (!surface.IsDisposed)
            {
                surface.RootVisual = null;
                surface.Dispose();
            }
            surface = null;
            parent = IntPtr.Zero;
        }

        private static void OnRegionChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args)
        {
            if (args.Category == Microsoft.Win32.UserPreferenceCategory.Locale || args.Category == Microsoft.Win32.UserPreferenceCategory.General)
                TimeZoneInfo.ClearCachedData();
        }

        private static void OnClockChanged(object sender, EventArgs args) { TimeZoneInfo.ClearCachedData(); }

        public void Dispose()
        {
            checkTimer.Stop();
            preferences.Changed -= OnPreferenceChanged;
            Microsoft.Win32.SystemEvents.TimeChanged -= OnClockChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnRegionChanged;
            CloseSurface();
        }
    }
}
