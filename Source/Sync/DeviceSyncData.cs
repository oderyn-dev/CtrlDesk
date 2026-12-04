using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace CtrlDesk
{
    internal sealed class DeviceSyncError : Exception
    {
        internal readonly int Status;
        internal DeviceSyncError(int status) { Status = status; }
    }

    internal static class DeviceSecrets
    {
        internal static string RandomToken()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');
        }

        internal static string Hex(byte[] bytes) { return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant(); }

        internal static string Hash(byte[] bytes)
        { using (var sha = SHA256.Create()) return Hex(sha.ComputeHash(bytes)); }

        internal static bool Equal(string a, string b)
        {
            if (a == null || b == null || a.Length != b.Length) return false;
            var differences = 0;
            for (int i = 0; i < a.Length; i++) differences |= a[i] ^ b[i];
            return differences == 0;
        }
    }

    internal sealed class DeviceSyncData
    {
        private readonly PlannerStore planner;
        private readonly CloudLibrary cloud;
        private readonly byte[] key;
        internal DeviceSyncData(PlannerStore store, CloudLibrary library, string secret)
        { planner = store; cloud = library; key = Encoding.UTF8.GetBytes(secret); }

        private string Opaque(string category, string id)
        {
            using (var mac = new HMACSHA256(key))
                return DeviceSecrets.Hex(mac.ComputeHash(Encoding.UTF8.GetBytes(category + "\n" + id)));
        }

        internal static DateTime Date(string value)
        {
            DateTime parsed;
            if (value == null || !DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out parsed) || parsed.Year < 1900 || parsed.Year > 9998)
                throw new DeviceSyncError(400);
            return parsed;
        }

        private static bool WorkTask(TodoEntry item)
        { return !CalendarVisibility.Personal(item.Activity) && item.Category != WorkCategory.Note; }

        private string TaskStamp(TodoEntry t)
        { return Opaque("task-version", t.Id + "\n" + (t.DeviceVersion ?? "original")); }

        internal object Snapshot(string first, string last)
        {
            var from = Date(first);
            var to = Date(last);
            if (to < from || (to - from).Days >= 62) throw new DeviceSyncError(400);
            if (planner.Problem != null) throw new DeviceSyncError(503);
            var entries = planner.EventsBetween(from, to).AsEnumerable();
            if (cloud != null) entries = entries.Concat(cloud.Events ?? new CalendarEntry[0]);
            var events = entries.Where(e => !e.IsTask && !e.IsBusyPlaceholder && !e.WeekOnly &&
                e.Category != WorkCategory.Note && CalendarVisibility.Details(CalendarAudience.Work, e) && e.InPeriod(from,to))
                .OrderBy(e => e.Start).ThenBy(e => e.Id, StringComparer.Ordinal).Select(e => new {
                    id = Opaque("event", (e.SubscriptionKey ?? "") + "\n" + e.Id + "\n" + e.OccurrenceDay.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture)),
                    title = e.Title ?? "", day = PlannerStore.DayKey(e.Start), endDay = PlannerStore.DayKey(e.LastDay),
                    start = e.AllDay ? "" : e.Start.ToString("HH:mm",CultureInfo.InvariantCulture),
                    end = e.AllDay || e.End <= e.Start ? "" : e.End.ToString("HH:mm",CultureInfo.InvariantCulture),
                    allDay = e.AllDay, kind = e.Category == WorkCategory.Meeting || e.Activity == DesignActivity.CustomerMeeting ? "meeting" : "event"
                }).ToArray();
            var tasks = planner.Tasks.Where(WorkTask).Select(t => new {
                id = Opaque("task", t.Id), title = t.Title, done = t.Completed,
                due = t.Due.HasValue ? PlannerStore.DayKey(t.Due.Value) : "", stamp = TaskStamp(t)
            }).ToArray();
            return new { version = 1, from = first, to = last, zone = ZoneName(planner.DisplayZone), events = events, tasks = tasks };
        }

        // A device sends the wall-clock time it showed the person; store it as the same instant on the PC's clock.
        internal static void FromDeviceClock(string zone, TimeZoneInfo pc, ref string day, ref string start)
        {
            var source = zone.Length > 64 ? null : NodaTime.DateTimeZoneProviders.Tzdb.GetZoneOrNull(zone);
            if (source == null) throw new DeviceSyncError(400);
            var date = Date(day);
            var clock = DateTime.ParseExact(start, "HH:mm", CultureInfo.InvariantCulture);
            var local = new NodaTime.LocalDateTime(date.Year, date.Month, date.Day, clock.Hour, clock.Minute);
            var utc = source.AtLeniently(local).ToInstant().ToDateTimeUtc();
            var moved = TimeZoneInfo.ConvertTimeFromUtc(utc, pc);
            day = moved.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            start = moved.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        // Event times are wall-clock times in the PC's display zone. The IANA name lets a device in another
        // zone say so; "" when the Windows zone has no IANA equivalent.
        internal static string ZoneName(TimeZoneInfo zone)
        {
            string name;
            return zone != null && NodaTime.TimeZones.TzdbDateTimeZoneSource.Default.WindowsMapping.PrimaryMapping
                .TryGetValue(zone.Id, out name) ? name : "";
        }

        internal void SetTask(string id, bool done, string stamp)
        {
            if (planner.Problem != null) throw new DeviceSyncError(503);
            var item = planner.Tasks.FirstOrDefault(t => WorkTask(t) && DeviceSecrets.Equal(Opaque("task",t.Id),id));
            if (item == null) throw new DeviceSyncError(404);
            if (item.Completed == done) return;
            if (!DeviceSecrets.Equal(TaskStamp(item),stamp)) throw new DeviceSyncError(409);
            planner.SetDone(item.Id, done);
        }

        internal void Capture(string id, string day, string title, string start, string kind, string zone = null)
        {
            Guid uuid;
            if (!Guid.TryParseExact(id,"D",out uuid) || uuid == Guid.Empty || !String.Equals(uuid.ToString("D"),id,StringComparison.OrdinalIgnoreCase))
                throw new DeviceSyncError(400);
            Date(day);
            if (title == null || title.Length > 200 || title.Any(Char.IsControl) || String.IsNullOrWhiteSpace(title) ||
                start == null || (kind != "event" && kind != "task")) throw new DeviceSyncError(400);
            DateTime clock;
            if (start != "" && !DateTime.TryParseExact(start,"HH:mm",CultureInfo.InvariantCulture,DateTimeStyles.None,out clock))
                throw new DeviceSyncError(400);
            title = title.Trim();
            // A zone-less request keeps the original fingerprint so retries from older devices still match.
            var fingerprint = Opaque("request", String.Join("\n",kind,day,start,title) + (String.IsNullOrEmpty(zone) ? "" : "\n" + zone));
            if (!String.IsNullOrEmpty(zone) && start != "") FromDeviceClock(zone, planner.DisplayZone, ref day, ref start);
            planner.CaptureDeviceEntry(uuid.ToString("N"), fingerprint, day, title, start, kind == "task");
        }
    }

    internal sealed partial class PlannerStore
    {
        // A new revision distinguishes edits even if the user toggles a task twice or undoes an edit.
        private void StampDeviceTasks(PlannerDocument next)
        {
            if (Object.ReferenceEquals(document.Tasks, next.Tasks)) return;
            var previous = document.Tasks.ToDictionary(t => t.Id, StringComparer.Ordinal);
            next.Tasks = next.Tasks.Select(task => {
                PlannerTask old;
                if (previous.TryGetValue(task.Id, out old) && Object.ReferenceEquals(old, task)) return task;
                var copy = task.Copy(); copy.DeviceVersion = Guid.NewGuid().ToString("N");
                return copy;
            }).ToArray();
        }

        // The request receipt and row survive or fail together via the planner's atomic replacement.
        internal void CaptureDeviceEntry(string uuid, string fingerprint, string day, string title, string start, bool task)
        {
            if (Problem != null) throw new DeviceSyncError(503);
            var receipts = document.DeviceReceipts ?? new Dictionary<string,string>();
            string seen;
            if (receipts.TryGetValue(uuid,out seen))
            {
                if (DeviceSecrets.Equal(seen,fingerprint)) return;
                throw new DeviceSyncError(409);
            }
            var id = "device-" + uuid;
            if (Task(id) != null || Appointment(id) != null) throw new DeviceSyncError(409);
            var next = new PlannerDocument { Appointments = document.Appointments, Tasks = document.Tasks,
                DeviceReceipts = new Dictionary<string,string>(receipts) { {uuid,fingerprint} } };
            if (task)
            {
                var item = new PlannerTask { Id = id, Title = title, DueDay = day, DueTime = start, Category = WorkCategory.Task,
                    Activity = DesignActivity.General };
                item.ToEntry();
                next.Tasks = next.Tasks.Concat(new[]{item}).ToArray();
            }
            else
            {
                var item = new PlannerAppointment { Id = id, Day = day, Title = title, StartsAt = start, Activity = DesignActivity.General,
                    Category = WorkClassification.ForTitle(title,WorkCategory.Automatic) == WorkCategory.Meeting ? WorkCategory.Meeting : WorkCategory.Schedule };
                ValidateAppointment(item);
                next.Appointments = next.Appointments.Concat(new[]{item}).ToArray();
            }
            Commit(next);
        }
    }
}
