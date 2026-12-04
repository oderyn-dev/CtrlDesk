using System;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace CtrlDesk
{
    internal sealed partial class CalendarView
    {
        // Border has no default automation peer. Expose the date, help text and selection to UI Automation.
        private sealed class DayCell : Border
        {
            protected override AutomationPeer OnCreateAutomationPeer() { return new DayPeer(this); }
        }

        private sealed class DayPeer : FrameworkElementAutomationPeer
        {
            internal DayPeer(DayCell cell) : base(cell) { }
            protected override string GetClassNameCore() { return "CalendarDay"; }
            protected override AutomationControlType GetAutomationControlTypeCore() { return AutomationControlType.DataItem; }
        }

        internal void FocusSelectedDay(bool explicitRequest = true)
        {
            Border cell;
            if (!IsVisible || rangeSettings.DetailView != null || !cells.TryGetValue(SelectedDay, out cell)) return;
            // The desktop is a no-activate child HWND. Closing its separate IME editor can restore
            // WPF's logical focus without returning Win32 keyboard input to the calendar.
            var host = PresentationSource.FromVisual(cell) as HwndSource;
            if (host == null || (!explicitRequest && NativeMethods.GetFocus() != host.Handle)) return;
            if (Window.GetWindow(cell) == null && NativeMethods.GetFocus() != host.Handle)
                NativeMethods.SetFocus(host.Handle);
            cell.Focus();
        }

        private void DayFocusChanged(object sender, KeyboardFocusChangedEventArgs e)
        {
            var cell = (Border)sender;
            if (cell.IsKeyboardFocused && SelectedDay != (DateTime)cell.Tag)
            {
                SelectedDay = (DateTime)cell.Tag;
                RenderSelection();
            }
            else
            {
                PaintCell(cell);
                UpdateFooter();
            }
        }

        private void DayKeyDown(object sender, KeyEventArgs e)
        {
            var cell = (Border)sender;
            if (e.OriginalSource != cell || Keyboard.Modifiers != ModifierKeys.None) return;
            var day = (DateTime)cell.Tag;
            DateTime next;
            switch (e.Key)
            {
                case Key.Left: next = day.AddDays(-1);
                break;
                case Key.Right: next = day.AddDays(1);
                break;
                case Key.Up: next = day.AddDays(-7);
                break;
                case Key.Down: next = day.AddDays(7);
                break;
                case Key.Home: next = Monday(day);
                break;
                case Key.End: next = Monday(day).AddDays(6);
                break;
                case Key.PageUp: next = day.AddMonths(-1);
                break;
                case Key.PageDown: next = day.AddMonths(1);
                break;
                case Key.F2:
                    e.Handled = true;
                    BeginQuickEntry(day);
                    return;
                case Key.Enter:
                case Key.Space:
                    e.Handled = true;
                    SelectedDay = day;
                    RenderSelection();
                    if (DaySelected != null) DaySelected(day);
                    return;
                default: return;
            }
            e.Handled = true;
            if (next.Year < 1900 || next.Year > 9997) return;
            SetDate(next);
            FocusSelectedDay();
        }

        private void RefreshGrid()
        {
            if (quickEntry != null && quickEntry.Editing)
            {
                renderAfterEntry = true;
                return;
            }
            Render();
        }
    }
}
