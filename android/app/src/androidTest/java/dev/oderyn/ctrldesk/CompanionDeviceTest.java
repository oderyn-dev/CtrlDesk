package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;
import static org.junit.Assume.assumeTrue;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.Context;
import android.content.Intent;
import android.net.Uri;
import android.view.View;
import android.view.ViewGroup;
import android.widget.LinearLayout;
import android.widget.RemoteViews;
import android.widget.TextView;

import androidx.test.ext.junit.runners.AndroidJUnit4;
import androidx.test.platform.app.InstrumentationRegistry;

import org.json.JSONArray;
import org.json.JSONObject;
import org.junit.Test;
import org.junit.runner.RunWith;

import java.io.File;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.time.Instant;
import java.time.LocalDate;
import java.time.YearMonth;
import java.util.UUID;
import java.util.concurrent.CountDownLatch;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicReference;

@RunWith(AndroidJUnit4.class)
public final class CompanionDeviceTest {
    private final Instrumentation inst = InstrumentationRegistry.getInstrumentation();
    private final Context context = inst.getTargetContext();
    private final DeskStore store = DeskStore.get(context);

    @Test
    public void widgetShowsRealMonthAndWeekLayoutsAndOpensTheTappedDate() {
        LocalDate date = LocalDate.of(2026, 12, 8);
        Agenda a = Agenda.example(YearMonth.from(date));
        inst.runOnMainSync(
                () -> {
                    for (int height : new int[] {300, 120}) {
                        RemoteViews remote =
                                CalendarWidget.layout(context, 88, height, YearMonth.from(date), a);
                        View rendered = remote.apply(context, new LinearLayout(context));
                        LinearLayout grid = rendered.findViewById(R.id.widget_days);
                        assertEquals(height == 300 ? 6 : 2, grid.getChildCount());
                        for (int i = 0; i < grid.getChildCount(); i++)
                            assertEquals(7, ((LinearLayout) grid.getChildAt(i)).getChildCount());
                        assertTrue(
                                ((TextView) rendered.findViewById(R.id.widget_status))
                                        .getText()
                                        .toString()
                                        .contains("예시"));
                    }
                });
        Intent intent =
                new Intent(context, DeskActivity.class)
                        .setAction(Intent.ACTION_VIEW)
                        .setData(Uri.parse("ctrldesk-local://day/" + date))
                        .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK);
        Activity activity = inst.startActivitySync(intent);
        try {
            inst.runOnMainSync(
                    () -> {
                        View root = activity.getWindow().getDecorView();
                        assertTrue(hasText(root, "2026년 12월"));
                        assertTrue(hasText(root, "12월 8일 화요일"));
                    });
        } finally {
            inst.runOnMainSync(activity::finish);
        }
    }

    @Test
    public void deviceKeyEncryptsPrivateFields() throws Exception {
        String first = Vault.seal("합성 회의 결정");
        String second = Vault.seal("합성 회의 결정");
        assertNotEquals(first, second);
        assertFalse(first.contains("합성"));
        assertEquals("합성 회의 결정", Vault.read(first));
    }

    @Test
    public void queuedLocalChangesSurviveReloadAndStaleTaskUsesPcState() throws Exception {
        emptyFixtureOnly();
        PairEndpoint pc = new PairEndpoint("127.0.0.1", 1, zeros(), "");
        LocalDate day = LocalDate.of(2026, 12, 8);
        YearMonth month = YearMonth.from(day);
        try {
            store.bind(pc, "synthetic-local-token");
            String session = store.session().key;
            JSONObject data =
                    new JSONObject()
                            .put("version", 1)
                            .put("from", Agenda.first(month).toString())
                            .put("to", Agenda.last(month).toString())
                            .put("events", new JSONArray())
                            .put(
                                    "tasks",
                                    new JSONArray()
                                            .put(
                                                    new JSONObject()
                                                            .put("id", "qa-task")
                                                            .put("title", "도면 출도")
                                                            .put("done", false)
                                                            .put("due", day.toString())
                                                            .put("stamp", "qa-v1")));
            store.storeMonth(session, month, data);
            store.create(day, "가상 회의", "09:30", false);
            store.toggle(store.view(month).due(day).get(0));
            store.close();
            Agenda local = store.view(month);
            assertTrue(local.due(day).get(0).done);
            assertEquals(1, local.on(day).size());
            assertEquals(2, local.waiting);
            for (DeskStore.Op op : store.operations())
                if (op.type.equals("toggle")) store.mark(session, op.id, "issue");
            Agenda conflict = store.view(month);
            assertEquals(1, conflict.problems);
            assertFalse(conflict.due(day).get(0).done);
            store.clearIssues();
            assertEquals(1, store.pendingCount());
            JSONObject old =
                    new JSONObject()
                            .put("id", UUID.randomUUID().toString())
                            .put("text", "만료한 가상 글")
                            .put("createdUtc", Instant.now().minusSeconds(90_000).toString());
            JSONObject recent =
                    new JSONObject()
                            .put("id", UUID.randomUUID().toString())
                            .put("text", "최근 가상 글")
                            .put("createdUtc", Instant.now().toString());
            store.storeMemos(session, new JSONArray().put(old).put(recent));
            assertEquals(1, store.memos().size());
            recent.put("createdUtc", Instant.now().toString().replace("Z", "+00:00"));
            store.storeMemos(session, new JSONArray().put(recent));
            assertEquals(1, store.memos().size());
            store.removeMemo(store.memos().get(0).id);
            store.storeMemos(session, new JSONArray().put(recent));
            assertTrue(store.memos().isEmpty());
        } finally {
            store.unlink();
        }
    }

    @Test
    public void authenticatedPcRoundTripAndOfflineReplay() throws Exception {
        emptyFixtureOnly();
        File linkFile = new File(context.getFilesDir(), "qa-pair.txt");
        assumeTrue(
                "Configure the loopback synthetic PC fixture for the end-to-end case",
                linkFile.isFile());
        String link = new String(Files.readAllBytes(linkFile.toPath()), StandardCharsets.UTF_8);
        Files.delete(linkFile.toPath());
        PairEndpoint pc = PairEndpoint.parse(link);
        assertTrue(
                "The test accepts only the isolated loopback fixture",
                "127.0.0.1".equals(pc.host) || "10.0.2.2".equals(pc.host));
        YearMonth month = YearMonth.now();
        try {
            DeskApi wrong = new DeskApi(new PairEndpoint(pc.host, pc.port, zeros(), pc.code));
            boolean rejected = false;
            try {
                wrong.call(
                        "POST",
                        "/v1/pair",
                        null,
                        new JSONObject().put("code", pc.code).put("name", "fixture-reject"));
            } catch (javax.net.ssl.SSLException expected) {
                rejected = true;
            }
            assertTrue("An invalid certificate pin must abort before OTP transmission", rejected);
            CountDownLatch paired = new CountDownLatch(1);
            AtomicReference<String> error = new AtomicReference<>();
            SyncEngine.pair(
                    context,
                    pc,
                    month,
                    value -> {
                        error.set(value);
                        paired.countDown();
                    });
            assertTrue(paired.await(25, TimeUnit.SECONDS));
            assertEquals("", error.get());
            sync(month);
            Agenda a = store.view(month);
            assertTrue(a.cached);
            assertEquals("", a.status);
            assertTrue(a.events.stream().anyMatch(e -> e.kind.equals("meeting")));
            assertFalse(a.events.stream().anyMatch(e -> e.title.contains("SECRET")));
            assertTrue(store.memos().stream().anyMatch(m -> m.text.contains("ECO")));
            DeskStore.Session auth = store.session();
            String flow = InstrumentationRegistry.getArguments().getString("roam", "");
            PairEndpoint moved = null;
            if (!flow.isEmpty()) {
                String moveUrl = exchange(flow, "move");
                moved = PairEndpoint.parse(moveUrl);
                assertTrue(moved.reconnect);
                assertEquals(auth.pc.pin, moved.pin);
                assertNotEquals(auth.pc.address(), moved.address());
                assertEquals("10.0.2.2", moved.host);
                final String mismatched = moveUrl.replace(moved.pin, zeros());
                org.junit.Assert.assertThrows(
                        IllegalArgumentException.class,
                        () -> store.prepareAddress(PairEndpoint.parse(mismatched)));
                DeskStore.AddressChange old = store.prepareAddress(moved);
                DeskStore.AddressChange later = store.prepareAddress(moved);
                assertFalse(store.applyAddress(old));
                store.cancelAddress(later);
                assertFalse(store.applyAddress(later));
                assertEquals(auth.pc.address(), store.session().pc.address());
                assertEquals(1, store.memos().size());
                store.draft("닫았다 여는 합성 회의 초안");
            } else store.bind(new PairEndpoint(pc.host, 1, pc.pin, ""), auth.token);
            String unique = UUID.randomUUID().toString().substring(0, 8),
                    title = "안드로이드 시험 " + unique;
            LocalDate day = LocalDate.now();
            store.create(day, title, "09:30", false);
            store.create(day, "할 일 " + unique, "", true);
            store.toggle(a.tasks.get(0));
            store.sendMemo("기기에서 선택한 합성 텍스트 " + unique);
            store.removeMemo(store.memos().get(0).id);
            sync(month);
            assertTrue(!store.view(month).status.isEmpty());
            assertEquals(5, store.pendingCount());
            store.close();
            assertTrue(
                    store.view(month).on(day).stream()
                            .anyMatch(e -> e.title.equals(title) && e.pending));
            if (moved != null) {
                PairEndpoint unavailable =
                        PairEndpoint.parse(
                                "ctrldesk://reconnect?host=10.0.2.2&port=1&pin=" + pc.pin);
                assertFalse(reconnect(unavailable, month).isEmpty());
                assertEquals(auth.pc.address(), store.session().pc.address());
                assertEquals(5, store.pendingCount());
                assertEquals("", reconnect(moved, month));
                assertEquals(auth.key, store.session().key);
                assertEquals(auth.token, store.session().token);
                assertNotEquals(auth.route, store.session().route);
                assertEquals(moved.address(), store.session().pc.address());
                assertEquals("닫았다 여는 합성 회의 초안", store.draft());
            } else store.bind(pc, auth.token);
            sync(month);
            sync(month);
            Agenda finalAgenda = store.view(month);
            assertEquals("", finalAgenda.status);
            assertEquals(0, store.pendingCount());
            assertEquals(
                    1,
                    finalAgenda.on(day).stream()
                            .filter(e -> e.title.equals(title) && !e.pending)
                            .count());
            assertTrue(finalAgenda.tasks.stream().anyMatch(t -> t.title.equals("할 일 " + unique)));
            assertTrue(
                    finalAgenda.tasks.stream()
                            .anyMatch(
                                    t ->
                                            t.id.equals(a.tasks.get(0).id)
                                                    && t.done != a.tasks.get(0).done));
            assertTrue(store.memos().isEmpty());
            if (moved != null) {
                assertEquals("revoked", exchange(flow, "revoke"));
                store.sendMemo("철회 후 기기에 보관한 합성 글");
                DeskStore.Session before = store.session();
                assertTrue(reconnect(moved, month).contains("등록"));
                assertEquals(before.pc.address(), store.session().pc.address());
                assertEquals(auth.key, store.session().key);
                assertEquals(auth.token, store.session().token);
                assertEquals(1, store.pendingCount());
                assertEquals("닫았다 여는 합성 회의 초안", store.draft());
            }
        } finally {
            store.unlink();
            SyncJob.schedule(context);
        }
    }

    private String exchange(String flow, String stage) throws Exception {
        assertTrue(flow.matches("[a-f0-9]{32}"));
        java.nio.file.Path root = context.getFilesDir().toPath();
        Files.write(root.resolve("qa-" + flow + "-" + stage), new byte[] {1});
        java.nio.file.Path reply = root.resolve("qa-" + flow + "-" + stage + ".reply");
        for (int i = 0; i < 170 && !Files.isRegularFile(reply); i++) Thread.sleep(200);
        return new String(Files.readAllBytes(reply), StandardCharsets.UTF_8);
    }

    private String reconnect(PairEndpoint endpoint, YearMonth month) throws Exception {
        CountDownLatch finished = new CountDownLatch(1);
        AtomicReference<String> result = new AtomicReference<>();
        SyncEngine.reconnect(
                context,
                store.prepareAddress(endpoint),
                month,
                value -> {
                    result.set(value);
                    finished.countDown();
                });
        assertTrue("Address verification completed", finished.await(22, TimeUnit.SECONDS));
        return result.get();
    }

    private void emptyFixtureOnly() {
        assumeTrue(
                "Run data-changing tests on an explicitly designated isolated emulator",
                "true".equals(InstrumentationRegistry.getArguments().getString("isolated")));
        assertFalse("Never replace an existing PC connection during tests", store.paired());
    }

    private void sync(YearMonth month) throws Exception {
        CountDownLatch finished = new CountDownLatch(1);
        SyncEngine.request(context, month, finished::countDown);
        assertTrue("Sync completed", finished.await(35, TimeUnit.SECONDS));
    }

    private static String zeros() {
        return new String(new char[64]).replace('\0', '0');
    }

    private static boolean hasText(View view, String term) {
        if (view instanceof TextView && term.contentEquals(((TextView) view).getText()))
            return true;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++)
                if (hasText(group.getChildAt(i), term)) return true;
        }
        return false;
    }
}
