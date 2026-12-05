package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;

import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.Test;

import java.time.LocalDate;
import java.time.YearMonth;

public class AgendaTest {
    private final LocalDate from = LocalDate.parse("2026-11-30"),
            to = LocalDate.parse("2027-01-03");

    private JSONObject payload() throws Exception {
        return new JSONObject()
                .put("version", 1)
                .put("from", from.toString())
                .put("to", to.toString())
                .put("events", new JSONArray())
                .put("tasks", new JSONArray());
    }

    @Test
    public void allMonthsIncludeWholeMondayWeeks() {
        for (int y = 2024; y <= 2032; y++)
            for (int m = 1; m <= 12; m++) {
                YearMonth month = YearMonth.of(y, m);
                LocalDate first = Agenda.first(month), last = Agenda.last(month);
                assertEquals(1, first.getDayOfWeek().getValue());
                assertEquals(7, last.getDayOfWeek().getValue());
                assertFalse(first.isAfter(month.atDay(1)));
                assertFalse(last.isBefore(month.atEndOfMonth()));
                long span = java.time.temporal.ChronoUnit.DAYS.between(first, last) + 1;
                assertTrue(span == 28 || span == 35 || span == 42);
            }
    }

    @Test
    public void multiDayEventsAreInclusiveAndDeduplicated() throws Exception {
        JSONObject p = payload(),
                e =
                        new JSONObject()
                                .put("id", "e")
                                .put("title", "서보 도면 승인")
                                .put("day", "2026-12-31")
                                .put("endDay", "2027-01-02")
                                .put("start", "09:30")
                                .put("end", "10:30")
                                .put("allDay", false)
                                .put("kind", "meeting");
        p.getJSONArray("events").put(e).put(e);
        Agenda a = Agenda.read(p, from, to);
        assertEquals(1, a.on(LocalDate.parse("2027-01-02")).size());
        assertTrue(a.on(LocalDate.parse("2027-01-03")).isEmpty());
        assertEquals("09:30", a.on(LocalDate.parse("2027-01-01")).get(0).time);
    }

    @Test
    public void tasksKeepRevisionAndUndatedState() throws Exception {
        JSONObject p = payload();
        p.getJSONArray("tasks")
                .put(
                        new JSONObject()
                                .put("id", "t")
                                .put("title", "요청서")
                                .put("due", JSONObject.NULL)
                                .put("done", false)
                                .put("stamp", "r1"));
        Agenda.Task t = Agenda.read(p, from, to).tasks.get(0);
        assertNull(t.due);
        assertEquals("r1", t.stamp);
    }

    @Test
    public void rejectsUnknownProtocolAndInvalidTimes() {
        assertThrows(Exception.class, () -> Agenda.read(payload().put("version", 2), from, to));
        assertThrows(Exception.class, () -> Agenda.read(payload(), from.minusDays(1), to));
        assertThrows(Exception.class, () -> Agenda.clock("29:21"));
        assertThrows(Exception.class, () -> Agenda.clock("9:0"));
    }

    @Test
    public void sampleIsExplicitLocalAndOnlyUsesSyntheticTitles() {
        Agenda a = Agenda.example(YearMonth.of(2026, 12));
        assertTrue(a.demo);
        assertFalse(a.events.isEmpty());
        assertTrue(a.events.stream().allMatch(e -> e.id.startsWith("demo-")));
    }

    @Test
    public void pcZoneIsReadAndNamedOnlyWhenTheClockDiffers() throws Exception {
        assertEquals("", Agenda.read(payload(), from, to).zone);
        assertEquals("Asia/Seoul", Agenda.read(payload().put("zone", "Asia/Seoul"), from, to).zone);
        java.time.Instant now = java.time.Instant.parse("2026-12-04T01:00:00Z");
        java.time.ZoneId bacNinh = java.time.ZoneId.of("Asia/Ho_Chi_Minh");
        assertEquals("이 기기 시간대로 바꿔 표시 (PC UTC+09:00)", Agenda.zoneNotice("Asia/Seoul", bacNinh, now));
        assertEquals("", Agenda.zoneNotice("Asia/Bangkok", bacNinh, now));
        assertEquals("", Agenda.zoneNotice("", bacNinh, now));
        assertEquals("", Agenda.zoneNotice("Not/AZone", bacNinh, now));
    }

    @Test
    public void seoulTimesAreShownOnTheBacNinhClock() throws Exception {
        java.time.ZoneId bacNinh = java.time.ZoneId.of("Asia/Ho_Chi_Minh");
        JSONObject p = payload().put("zone", "Asia/Seoul");
        p.getJSONArray("events")
                .put(new JSONObject().put("id", "a").put("title", "아침 회의").put("day", "2026-12-03")
                        .put("endDay", "2026-12-03").put("start", "08:30").put("end", "09:30").put("allDay", false))
                .put(new JSONObject().put("id", "b").put("title", "자정 넘김").put("day", "2026-12-03")
                        .put("endDay", "2026-12-03").put("start", "01:00").put("end", "00:00").put("allDay", false))
                .put(new JSONObject().put("id", "c").put("title", "종일").put("day", "2026-12-03")
                        .put("endDay", "2026-12-03").put("start", "").put("end", "").put("allDay", true));
        Agenda a = Agenda.read(p, from, to, bacNinh);
        Agenda.Entry morning = a.events.get(0), late = a.events.get(1), allDay = a.events.get(2);
        assertEquals("06:30", morning.time);
        assertEquals("07:30", morning.end);
        assertEquals(LocalDate.parse("2026-12-03"), morning.day);
        assertEquals(LocalDate.parse("2026-12-02"), late.day);
        assertEquals("23:00", late.time);
        assertEquals("22:00", late.end);
        assertEquals(LocalDate.parse("2026-12-03"), late.last);
        assertEquals("", allDay.time);
        assertEquals(LocalDate.parse("2026-12-03"), allDay.day);
        assertEquals("08:30", Agenda.read(p, from, to, java.time.ZoneId.of("Asia/Seoul")).events.get(0).time);
    }

    @Test
    public void sharedExampleResponseReadsTheSameOnEveryPlatform() throws Exception {
        // docs/design/device-sync-agenda.example.json is the reference body for PC, Android and Apple.
        java.nio.file.Path file = java.nio.file.Paths.get("../../docs/design/device-sync-agenda.example.json");
        if (!java.nio.file.Files.exists(file)) file = java.nio.file.Paths.get("docs/design/device-sync-agenda.example.json");
        JSONObject p = new JSONObject(new String(java.nio.file.Files.readAllBytes(file), java.nio.charset.StandardCharsets.UTF_8));
        Agenda a = Agenda.read(p, LocalDate.parse("2026-11-30"), LocalDate.parse("2027-01-10"),
                java.time.ZoneId.of("Asia/Ho_Chi_Minh"));
        assertEquals("Asia/Seoul", a.zone);
        assertEquals(LocalDate.parse("2026-12-03"), a.events.get(0).day);
        assertEquals("23:30", a.events.get(0).time);
        assertEquals(LocalDate.parse("2026-12-09"), a.events.get(1).last);
        assertEquals(2, a.tasks.size());
    }
}
