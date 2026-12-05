package dev.oderyn.ctrldesk;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.time.DateTimeException;
import java.time.Instant;
import java.time.LocalDate;
import java.time.LocalDateTime;
import java.time.LocalTime;
import java.time.ZoneId;
import java.time.ZoneOffset;
import java.time.ZonedDateTime;
import java.time.YearMonth;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.Comparator;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;

final class Agenda {
    static final DateTimeFormatter CLOCK = DateTimeFormatter.ofPattern("HH:mm", Locale.ROOT);
    static final String[] DAYS = {"월", "화", "수", "목", "금", "토", "일"};

    static LocalDate first(YearMonth month) {
        LocalDate day = month.atDay(1);
        return day.minusDays(day.getDayOfWeek().getValue() - 1);
    }

    static LocalDate last(YearMonth month) {
        LocalDate day = month.atEndOfMonth();
        return day.plusDays(7 - day.getDayOfWeek().getValue());
    }

    static final class Entry {
        final String id, title, time, end, kind;
        final LocalDate day, last;
        final boolean pending;

        Entry(
                String id,
                String title,
                LocalDate day,
                LocalDate last,
                String time,
                String end,
                String kind,
                boolean pending) {
            this.id = id;
            this.title = title;
            this.day = day;
            this.last = last;
            this.time = time;
            this.end = end;
            this.kind = kind;
            this.pending = pending;
        }

        boolean on(LocalDate date) {
            return !date.isBefore(day) && !date.isAfter(last);
        }
    }

    static final class Task {
        final String id, title, stamp;
        final LocalDate due;
        boolean done, pending;

        Task(String id, String title, LocalDate due, boolean done, String stamp) {
            this.id = id;
            this.title = title;
            this.due = due;
            this.done = done;
            this.stamp = stamp;
        }
    }

    final List<Entry> events = new ArrayList<>();
    final List<Task> tasks = new ArrayList<>();
    boolean cached, demo;
    long updated;
    int waiting, problems;
    String status = "";
    /** IANA zone whose wall clock the PC used for event times; "" when the PC did not say. */
    String zone = "";

    /**
     * A notice when the PC's clock is offset from this device's, since event times are shown as the PC
     * sent them. Empty when the offsets match now or the PC's zone is unknown.
     */
    static String zoneNotice(String pcZone, ZoneId local, Instant now) {
        if (pcZone == null || pcZone.isEmpty()) return "";
        ZoneOffset pc;
        try {
            pc = ZoneId.of(pcZone).getRules().getOffset(now);
        } catch (DateTimeException e) {
            return "";
        }
        if (pc.equals(local.getRules().getOffset(now))) return "";
        String offset = pc.getId().equals("Z") ? "UTC" : "UTC" + pc.getId();
        return "이 기기 시간대로 바꿔 표시 (PC " + offset + ")";
    }

    /** The PC's zone when it named a valid one, else null and times are shown as sent. */
    static ZoneId pcZone(String name) {
        if (name == null || name.isEmpty()) return null;
        try {
            return ZoneId.of(name);
        } catch (DateTimeException e) {
            return null;
        }
    }

    /** Re-expresses a timed event sent on the PC's clock on this device's clock. */
    static Entry toLocal(Entry e, ZoneId pc, ZoneId local) {
        if (pc == null || e.time.isEmpty()) return e;
        LocalDateTime start = LocalDateTime.of(e.day, LocalTime.parse(e.time));
        ZonedDateTime from = start.atZone(pc).withZoneSameInstant(local);
        LocalDate last = e.last.plusDays(from.toLocalDate().toEpochDay() - e.day.toEpochDay());
        String end = "";
        if (!e.end.isEmpty()) {
            // endDay is the last day the event covers, so an end at 00:00 belongs to the following midnight.
            LocalDateTime finish = LocalDateTime.of(e.last, LocalTime.parse(e.end));
            if (!finish.isAfter(start)) finish = finish.plusDays(1);
            ZonedDateTime to = finish.atZone(pc).withZoneSameInstant(local);
            end = to.toLocalTime().format(CLOCK);
            last = to.toLocalTime().equals(LocalTime.MIDNIGHT) ? to.toLocalDate().minusDays(1) : to.toLocalDate();
            if (last.isBefore(from.toLocalDate())) last = from.toLocalDate();
        }
        return new Entry(e.id, e.title, from.toLocalDate(), last, from.toLocalTime().format(CLOCK), end, e.kind, e.pending);
    }

    List<Entry> on(LocalDate day) {
        List<Entry> result = new ArrayList<>();
        for (Entry item : events) if (item.on(day)) result.add(item);
        result.sort(
                Comparator.comparing((Entry e) -> e.time)
                        .thenComparing(e -> e.title)
                        .thenComparing(e -> e.id));
        return result;
    }

    List<Task> due(LocalDate day) {
        List<Task> result = new ArrayList<>();
        for (Task t : tasks) if (day.equals(t.due)) result.add(t);
        result.sort(Comparator.comparing((Task t) -> t.done).thenComparing(t -> t.title));
        return result;
    }

    static Agenda read(JSONObject data, LocalDate from, LocalDate to) throws JSONException {
        return read(data, from, to, ZoneId.systemDefault());
    }

    static Agenda read(JSONObject data, LocalDate from, LocalDate to, ZoneId local) throws JSONException {
        if (data.getInt("version") != 1
                || !from.toString().equals(data.getString("from"))
                || !to.toString().equals(data.getString("to")))
            throw new JSONException("Unexpected calendar range");
        Agenda result = new Agenda();
        result.zone = optional(data, "zone");
        ZoneId pc = pcZone(result.zone);
        JSONArray rows = data.getJSONArray("events");
        Set<String> seen = new HashSet<>();
        for (int i = 0; i < rows.length(); i++) {
            JSONObject r = rows.getJSONObject(i);
            String id = required(r, "id");
            if (!seen.add(id)) continue;
            LocalDate day = LocalDate.parse(required(r, "day"));
            String last = optional(r, "endDay");
            LocalDate endDay = last.isEmpty() ? day : LocalDate.parse(last);
            if (endDay.isBefore(day)) throw new JSONException("Invalid end");
            String start = r.getBoolean("allDay") ? "" : clock(optional(r, "start"));
            result.events.add(
                    toLocal(
                            new Entry(
                                    id,
                                    title(r, "제목 없는 일정"),
                                    day,
                                    endDay,
                                    start,
                                    clock(optional(r, "end")),
                                    optional(r, "kind"),
                                    false),
                            pc,
                            local));
        }
        JSONArray tasks = data.getJSONArray("tasks");
        seen.clear();
        for (int i = 0; i < tasks.length(); i++) {
            JSONObject r = tasks.getJSONObject(i);
            String id = required(r, "id");
            if (!seen.add(id)) continue;
            String due = optional(r, "due");
            result.tasks.add(
                    new Task(
                            id,
                            title(r, "제목 없는 할 일"),
                            due.isEmpty() ? null : LocalDate.parse(due),
                            r.getBoolean("done"),
                            required(r, "stamp")));
        }
        result.cached = true;
        return result;
    }

    private static String title(JSONObject row, String fallback) {
        String value = optional(row, "title").trim();
        return value.isEmpty() ? fallback : value;
    }

    static String required(JSONObject o, String key) throws JSONException {
        if (o.isNull(key) || o.getString(key).trim().isEmpty())
            throw new JSONException("Missing field " + key);
        return o.getString(key);
    }

    static String optional(JSONObject o, String key) {
        return o.isNull(key) ? "" : o.optString(key, "");
    }

    static String clock(String str) {
        if (str.isEmpty()) return "";
        if (!str.matches("\\d{2}:\\d{2}")) throw new IllegalArgumentException("시간은 09:30처럼 입력하세요.");
        return LocalTime.parse(str).format(CLOCK);
    }

    static Agenda example(YearMonth month) {
        Agenda result = new Agenda();
        result.demo = true;
        result.cached = true;
        LocalDate today = LocalDate.now(),
                sample = month.equals(YearMonth.from(today)) ? today : month.atDay(8);
        String[] names = {"고객사 도면 검토", "서보 사양 협의", "배선도 출도", "FAT 준비 회의"};
        for (int i = 0; i < names.length; i++) {
            LocalDate date = sample.plusDays(i == 0 ? 0 : i * 3);
            result.events.add(
                    new Entry(
                            "demo-" + i,
                            names[i],
                            date,
                            date,
                            i == 2 ? "" : "09:30",
                            i == 2 ? "" : "10:00",
                            i == 2 ? "event" : "meeting",
                            false));
        }
        String[] other = {"BOM 검토", "도면 출도", "PLC 발주", "고객사 회의", "FAT 점검", "배선도 승인"};
        int[] dates = {2, 7, 14, 17, 22, 26};
        for (int i = 0; i < other.length; i++) {
            LocalDate d = month.atDay(dates[i]);
            if (!d.equals(sample))
                result.events.add(
                        new Entry(
                                "demo-month-" + i,
                                other[i],
                                d,
                                d,
                                i == 3 ? "14:00" : "",
                                "",
                                i == 3 ? "meeting" : "event",
                                false));
        }
        result.tasks.add(new Task("demo-task", "검토 도면 전달", sample, false, ""));
        return result;
    }
}
