package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;
import static org.junit.Assume.assumeTrue;

import android.Manifest;
import android.app.Instrumentation;
import android.app.UiAutomation;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.os.SystemClock;
import android.view.View;
import android.view.ViewGroup;
import android.view.accessibility.AccessibilityNodeInfo;
import android.widget.EditText;
import android.widget.TextView;

import androidx.test.core.app.ActivityScenario;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import androidx.test.platform.app.InstrumentationRegistry;

import org.junit.After;
import org.junit.Before;
import org.junit.Test;
import org.junit.runner.RunWith;

import java.io.File;
import java.nio.file.Files;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.function.BooleanSupplier;

@RunWith(AndroidJUnit4.class)
public final class MeetingRecorderTest {
    private final Instrumentation inst = InstrumentationRegistry.getInstrumentation();
    private final Context ctx = inst.getTargetContext();
    private final String date = "2026-12-03", id = UUID.randomUUID().toString();
    private String scope;
    private DeskStore store;
    private boolean wasDemo;
    private MeetingFiles files;
    private ActivityScenario<MeetingRecorderActivity> scene;

    @Before
    public void setup() throws Exception {
        assumeTrue(
                "isolated test device",
                "true".equals(InstrumentationRegistry.getArguments().getString("isolated")));
        store = DeskStore.get(ctx);
        wasDemo = store.demo();
        scope = store.paired() ? store.pin() : "demo:" + date;
        if (!store.paired()) store.demo(true);
        files = new MeetingFiles(ctx.getNoBackupFilesDir(), scope, id);
    }

    @After
    public void cleanup() {
        if (scene != null) scene.close();
        if (files != null) for (File f : files.clips()) files.delete(f);
        if (store != null) store.demo(wasDemo);
    }

    private void launch() {
        scene =
                ActivityScenario.launch(
                        new Intent(ctx, MeetingRecorderActivity.class)
                                .putExtra("meeting", id)
                                .putExtra("pc", scope)
                                .putExtra("day", date)
                                .putExtra("title", "합성 검증 회의"));
    }

    private static TextView named(View v, String name) {
        if (v instanceof TextView
                && (name.contentEquals(((TextView) v).getText())
                        || name.equals(
                                v.getContentDescription() == null
                                        ? ""
                                        : v.getContentDescription().toString())))
            return (TextView) v;
        if (v instanceof ViewGroup) {
            ViewGroup g = (ViewGroup) v;
            for (int i = 0; i < g.getChildCount(); i++) {
                TextView match = named(g.getChildAt(i), name);
                if (match != null) return match;
            }
        }
        return null;
    }

    private static EditText editor(View v, String name) {
        if (v instanceof EditText && name.equals(v.getContentDescription())) return (EditText) v;
        if (v instanceof ViewGroup) {
            ViewGroup g = (ViewGroup) v;
            for (int i = 0; i < g.getChildCount(); i++) {
                EditText e = editor(g.getChildAt(i), name);
                if (e != null) return e;
            }
        }
        return null;
    }

    private void click(String name) {
        scene.onActivity(
                a -> {
                    TextView v = named(a.getWindow().getDecorView(), name);
                    assertNotNull(name, v);
                    v.performClick();
                });
    }

    private boolean shown(String name) {
        AtomicBoolean found = new AtomicBoolean();
        scene.onActivity(a -> found.set(named(a.getWindow().getDecorView(), name) != null));
        return found.get();
    }

    private static void waitFor(String reason, BooleanSupplier predicate) {
        long end = SystemClock.elapsedRealtime() + 8500;
        do {
            if (predicate.getAsBoolean()) return;
            SystemClock.sleep(80);
        } while (SystemClock.elapsedRealtime() < end);
        fail(reason);
    }

    @Test
    public void recordingPlaybackConfirmedTextAndCorrectionsSurviveRecreate() throws Exception {
        byte[] pcm;
        File fixture = new File(ctx.getFilesDir(), "qa-meeting-voice.raw");
        if (fixture.isFile()) pcm = Files.readAllBytes(fixture.toPath());
        else {
            pcm = new byte[MeetingFiles.RATE * 2 * 3];
            for (int i = 0; i < pcm.length; i += 2) {
                short sample =
                        (short) (5000 * Math.sin(2 * Math.PI * 440 * i / (2 * MeetingFiles.RATE)));
                pcm[i] = (byte) sample;
                pcm[i + 1] = (byte) (sample >> 8);
            }
        }
        try (MeetingFiles.Recording r = files.newRecording()) {
            r.write(pcm, pcm.length);
        }
        launch();
        assertTrue(shown("녹음 시작"));
        click("듣기");
        assertTrue(shown("멈춤"));
        click("멈춤");
        String d = "합성 검토를 승인했습니다.", t = "제가 내일 전달하겠습니다.";
        String topic1 = "커넥터 간격은 12mm로 측정했습니다.", topic2 = "케이블 반경은 40mm와 55mm에서 차이가 납니다.";
        scene.onActivity(
                a -> {
                    a.recognitionText("확정 전 임시 음절", false);
                    View window = a.getWindow().getDecorView();
                    assertEquals("", editor(window, "전사").getText().toString());
                    a.recognitionText("네.", true);
                    a.recognitionText(topic1, true);
                    a.recognitionText(topic1, true);
                    a.recognitionText(topic2, true);
                    a.recognitionText(d, true);
                    a.recognitionText(d, true);
                    a.recognitionText(t, true);
                    assertEquals(
                            "네.\n" + topic1 + "\n" + topic2 + "\n" + d + "\n" + t,
                            editor(window, "전사").getText().toString());
                    assertEquals(
                            topic1 + "\n" + topic2, editor(window, "주요 논의").getText().toString());
                });
        if ("true".equals(InstrumentationRegistry.getArguments().getString("screenshots"))) {
            inst.waitForIdleSync();
            android.graphics.Bitmap shot = inst.getUiAutomation().takeScreenshot();
            assertNotNull(shot);
            try (java.io.FileOutputStream out =
                    new java.io.FileOutputStream(
                            new File(ctx.getFilesDir(), "qa-meeting-record.png"))) {
                assertTrue(shot.compress(android.graphics.Bitmap.CompressFormat.PNG, 100, out));
            } finally {
                shot.recycle();
            }
        }
        scene.onActivity(
                a -> {
                    View window = a.getWindow().getDecorView();
                    editor(window, "주요 논의").setText("내가 직접 고른 논의");
                    a.recognitionText("설치 공간은 80mm로 제한됩니다.", true);
                    assertEquals("내가 직접 고른 논의", editor(window, "주요 논의").getText().toString());
                    assertEquals(d, editor(window, "결정 사항").getText().toString());
                    assertEquals(t, editor(window, "후속 할 일").getText().toString());
                    editor(window, "결정 사항").setText("사용자가 수정한 결정");
                    editor(window, "직접 메모").setText("기기에만 저장한 메모");
                });
        click("회의록 저장");
        scene.recreate();
        assertTrue(shown("사용자가 수정한 결정"));
        assertTrue(shown("기기에만 저장한 메모"));
        assertEquals(t, files.read().actions);
        assertEquals("내가 직접 고른 논의", files.read().discussion);
        assertTrue(files.read().discussionEdited);
        assertTrue(files.read().transcript.contains(topic2));
        click("원문에서 다시 발췌");
        assertFalse(files.read().discussionEdited);
        assertTrue(files.read().discussion.contains(topic2));
        click("삭제");
        assertTrue(dialogButton("취소"));
        assertEquals(1, files.clips().length);
        click("삭제");
        assertTrue(dialogButton("삭제"));
        waitFor(
                "explicit confirmation deletes only the selected clip",
                () -> files.clips().length == 0);
        assertEquals("사용자가 수정한 결정", files.read().decisions);
    }

    private boolean dialogContains(String value) {
        AccessibilityNodeInfo root = inst.getUiAutomation().getRootInActiveWindow();
        if (root == null) return false;
        for (AccessibilityNodeInfo item : root.findAccessibilityNodeInfosByText(value))
            if (value.contentEquals(item.getText() == null ? "" : item.getText())) return true;
        return false;
    }

    private org.json.JSONObject event(String eventId, String title, String kind) throws Exception {
        return new org.json.JSONObject()
                .put("id", eventId)
                .put("title", title)
                .put("kind", kind)
                .put("day", date)
                .put("endDay", date)
                .put("allDay", false)
                .put("start", "09:30")
                .put("end", "10:00");
    }

    private static View agendaRow(View view, String title, String kind) {
        if (view.hasOnClickListeners() && named(view, title) != null && named(view, kind) != null)
            return view;
        if (view instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) view;
            for (int i = 0; i < group.getChildCount(); i++) {
                View row = agendaRow(group.getChildAt(i), title, kind);
                if (row != null) return row;
            }
        }
        return null;
    }

    private void openDeskRow(DeskActivity desk, String title, String kind) {
        inst.runOnMainSync(
                () -> {
                    View row = agendaRow(desk.getWindow().getDecorView(), title, kind);
                    assertNotNull("day agenda " + kind, row);
                    assertTrue("actual day agenda row", row.performClick());
                });
    }

    @Test
    public void calendarMeetingOpensRecorderAndOnlyConfirmedSelectionEntersPcOutbox()
            throws Exception {
        assumeTrue(!store.paired());
        String pin = String.format(java.util.Locale.ROOT, "%064x", 31);
        // Port 1 on this emulator is an offline peer. The exact encrypted queue can be inspected
        // before sync.
        store.bind(new PairEndpoint("127.0.0.1", 1, pin, ""), "synthetic-meeting-test");
        files = new MeetingFiles(ctx.getNoBackupFilesDir(), pin, id);
        java.time.YearMonth month = java.time.YearMonth.from(java.time.LocalDate.parse(date));
        String normal = "합성 일반 일정", meeting = "배선 설계 검토";
        try {
            store.storeMonth(
                    store.session().key,
                    month,
                    new org.json.JSONObject()
                            .put("version", 1)
                            .put("from", Agenda.first(month).toString())
                            .put("to", Agenda.last(month).toString())
                            .put("tasks", new org.json.JSONArray())
                            .put(
                                    "events",
                                    new org.json.JSONArray()
                                            .put(event(id, meeting, "meeting"))
                                            .put(
                                                    event(
                                                            UUID.randomUUID().toString(),
                                                            normal,
                                                            "event"))));
            Intent day =
                    new Intent(
                            Intent.ACTION_VIEW,
                            android.net.Uri.parse("ctrldesk-local://day/" + date),
                            ctx,
                            DeskActivity.class);
            DeskActivity desk =
                    (DeskActivity)
                            inst.startActivitySync(day.addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
            try {
                openDeskRow(desk, normal, "일정");
                waitFor("ordinary event details", () -> dialogContains(normal));
                assertFalse(dialogContains("녹음·회의록"));
                assertTrue(dialogButton("닫기"));
                Instrumentation.ActivityMonitor monitor =
                        inst.addMonitor(MeetingRecorderActivity.class.getName(), null, false);
                MeetingRecorderActivity a = null;
                try {
                    openDeskRow(desk, meeting, "회의");
                    assertTrue(dialogButton("녹음·회의록"));
                    a = (MeetingRecorderActivity) monitor.waitForActivityWithTimeout(5000);
                    assertNotNull("actual recorder launched by the calendar", a);
                    final MeetingRecorderActivity screen = a;
                    String source = "서두가 있습니다. 커넥터 도면을 검토했습니다. 내부 참고 문장입니다.";
                    String picked = "커넥터 도면";
                    inst.runOnMainSync(
                            () -> {
                                View root = screen.getWindow().getDecorView();
                                assertNotNull(named(root, meeting));
                                EditText decision = editor(root, "결정 사항");
                                decision.setText(source);
                                decision.requestFocus();
                                decision.setSelection(
                                        source.indexOf(picked),
                                        source.indexOf(picked) + picked.length());
                                assertTrue(named(root, "선택한 글 PC로").performClick());
                            });
                    waitFor("sender previews just selected text", () -> dialogContains(picked));
                    assertEquals(0, store.pendingCount());
                    assertTrue(dialogButton("취소"));
                    assertEquals(0, store.pendingCount());
                    inst.runOnMainSync(
                            () -> {
                                View root = screen.getWindow().getDecorView();
                                EditText decision = editor(root, "결정 사항");
                                decision.requestFocus();
                                decision.setSelection(
                                        source.indexOf(picked),
                                        source.indexOf(picked) + picked.length());
                                assertTrue(named(root, "선택한 글 PC로").performClick());
                            });
                    assertTrue(dialogButton("보내기"));
                    waitFor("explicit handoff", () -> store.pendingCount() == 1);
                    DeskStore.Op sent = store.operations().get(0);
                    assertEquals("send", sent.type);
                    assertEquals(picked, sent.body.getString("text"));
                    assertEquals("only UUID and selected text", 2, sent.body.length());
                    assertEquals(source, files.read().decisions);
                    assertEquals(0, files.clips().length);
                } finally {
                    if (a != null) {
                        final MeetingRecorderActivity screen = a;
                        inst.runOnMainSync(screen::finish);
                    }
                    inst.removeMonitor(monitor);
                    inst.waitForIdleSync();
                }
            } finally {
                inst.runOnMainSync(desk::finish);
            }
        } finally {
            if (pin.equals(store.pin())) store.unlink();
        }
    }

    @Test
    public void realWindowsHandshakeSendsOnlyConfirmedMeetingText() throws Exception {
        assumeTrue(!store.paired());
        File fixture = new File(ctx.getFilesDir(), "qa-recorder-pair.txt");
        assumeTrue("Optional Windows loopback fixture", fixture.isFile());
        PairEndpoint pc =
                PairEndpoint.parse(
                        new String(
                                Files.readAllBytes(fixture.toPath()),
                                java.nio.charset.StandardCharsets.UTF_8));
        Files.delete(fixture.toPath());
        assertEquals("Dedicated emulator bridge", "127.0.0.1", pc.host);
        java.time.YearMonth month = java.time.YearMonth.now();
        try {
            java.util.concurrent.CountDownLatch paired = new java.util.concurrent.CountDownLatch(1);
            java.util.concurrent.atomic.AtomicReference<String> error =
                    new java.util.concurrent.atomic.AtomicReference<>();
            SyncEngine.pair(
                    ctx,
                    pc,
                    month,
                    message -> {
                        error.set(message);
                        paired.countDown();
                    });
            assertTrue(paired.await(20, java.util.concurrent.TimeUnit.SECONDS));
            assertEquals("", error.get());
            java.util.concurrent.CountDownLatch cached = new java.util.concurrent.CountDownLatch(1);
            SyncEngine.request(ctx, month, cached::countDown);
            assertTrue(cached.await(20, java.util.concurrent.TimeUnit.SECONDS));
            Agenda.Entry meeting =
                    store.view(month).events.stream()
                            .filter(e -> "meeting".equals(e.kind))
                            .findFirst()
                            .orElseThrow(AssertionError::new);
            files = new MeetingFiles(ctx.getNoBackupFilesDir(), pc.pin, meeting.id);
            scene =
                    ActivityScenario.launch(
                            new Intent(ctx, MeetingRecorderActivity.class)
                                    .putExtra("meeting", meeting.id)
                                    .putExtra("pc", pc.pin)
                                    .putExtra("day", meeting.day.toString())
                                    .putExtra("title", meeting.title));
            final String source = "어제 발언. 단자 번호 확인. 내부 메모는 이 기기에만.";
            final String picked = "단자 번호 확인";
            scene.onActivity(
                    a -> {
                        View root = a.getWindow().getDecorView();
                        EditText text = editor(root, "직접 메모");
                        text.setText(source);
                        text.requestFocus();
                        text.setSelection(
                                source.indexOf(picked), source.indexOf(picked) + picked.length());
                        assertTrue(named(root, "선택한 글 PC로").performClick());
                    });
            waitFor("only selected words", () -> dialogContains(picked));
            assertEquals(0, store.pendingCount());
            assertTrue(dialogButton("보내기"));
            java.util.concurrent.CountDownLatch sent = new java.util.concurrent.CountDownLatch(1);
            SyncEngine.request(ctx, month, sent::countDown);
            assertTrue(sent.await(20, java.util.concurrent.TimeUnit.SECONDS));
            assertEquals("", store.view(month).status);
            assertEquals(0, store.pendingCount());
            assertEquals(source, files.read().memo);
        } finally {
            if (scene != null) {
                scene.close();
                scene = null;
            }
            if (pc.pin.equals(store.pin())) store.unlink();
        }
    }

    private boolean dialogButton(String wanted) {
        final AtomicBoolean ok = new AtomicBoolean();
        waitFor(
                "dialog button " + wanted,
                () -> {
                    AccessibilityNodeInfo root = inst.getUiAutomation().getRootInActiveWindow();
                    if (root == null) return false;
                    for (AccessibilityNodeInfo n : root.findAccessibilityNodeInfosByText(wanted))
                        if (wanted.contentEquals(n.getText() == null ? "" : n.getText())
                                && n.isClickable()
                                && n.performAction(AccessibilityNodeInfo.ACTION_CLICK)) {
                            ok.set(true);
                            return true;
                        }
                    return false;
                });
        inst.waitForIdleSync();
        return ok.get();
    }

    @Test
    @android.annotation.TargetApi(33)
    public void platformRecognizerReceivesExactlySuppliedPcmAndAnIgnoringProviderFallsBack()
            throws Exception {
        assumeTrue(android.os.Build.VERSION.SDK_INT >= 33);
        assumeTrue(
                ctx.checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                        == PackageManager.PERMISSION_GRANTED);
        launch();
        java.util.concurrent.CountDownLatch ready = new java.util.concurrent.CountDownLatch(1);
        java.util.concurrent.CountDownLatch finalText = new java.util.concurrent.CountDownLatch(1);
        java.util.concurrent.atomic.AtomicReference<String> result =
                new java.util.concurrent.atomic.AtomicReference<>("");
        java.util.concurrent.atomic.AtomicReference<MeetingSpeech> holder =
                new java.util.concurrent.atomic.AtomicReference<>();
        AtomicBoolean live = new AtomicBoolean(), partial = new AtomicBoolean();
        inst.runOnMainSync(
                () -> {
                    MeetingSpeech s =
                            new MeetingSpeech(
                                    ctx,
                                    new MeetingSpeech.Listener() {
                                        public void ready(boolean value) {
                                            live.set(value);
                                            ready.countDown();
                                        }

                                        public void text(String value, boolean confirmed) {
                                            if (confirmed) {
                                                result.set(value);
                                                finalText.countDown();
                                            } else partial.set(true);
                                        }

                                        public void unavailable() {
                                            finalText.countDown();
                                        }
                                    });
                    holder.set(s);
                    android.content.ComponentName service =
                            new android.content.ComponentName(
                                    inst.getContext().getPackageName(),
                                    "dev.oderyn.ctrldesk.SyntheticSpeechService");
                    s.start(android.speech.SpeechRecognizer.createSpeechRecognizer(ctx, service));
                });
        try {
            assertTrue(
                    "provider must consume injected sample before microphone readiness",
                    ready.await(7, java.util.concurrent.TimeUnit.SECONDS) && live.get());
            byte[] data = new byte[9600];
            for (int i = 0; i < data.length; i++) data[i] = (byte) (i * 17);
            java.util.zip.CRC32 crc = new java.util.zip.CRC32();
            crc.update(new byte[3200]);
            crc.update(data);
            for (int i = 0; i < data.length; i += 1600) {
                holder.get().write(java.util.Arrays.copyOfRange(data, i, i + 1600), 1600);
                SystemClock.sleep(50);
            }
            inst.runOnMainSync(() -> holder.get().finishInput());
            assertTrue(finalText.await(4, java.util.concurrent.TimeUnit.SECONDS));
            assertTrue(
                    "partial callback came over Android's real recognition service binder",
                    partial.get());
            assertEquals(
                    "synthetic PCM " + (3200 + data.length) + " " + crc.getValue(), result.get());
        } finally {
            inst.runOnMainSync(() -> holder.get().close());
        }
        java.util.concurrent.CountDownLatch rejected = new java.util.concurrent.CountDownLatch(1);
        live.set(true);
        inst.runOnMainSync(
                () -> {
                    MeetingSpeech s =
                            new MeetingSpeech(
                                    ctx,
                                    new MeetingSpeech.Listener() {
                                        public void ready(boolean value) {
                                            live.set(value);
                                            rejected.countDown();
                                        }

                                        public void text(String text, boolean finalResult) {}

                                        public void unavailable() {
                                            rejected.countDown();
                                        }
                                    });
                    holder.set(s);
                    android.content.ComponentName service =
                            new android.content.ComponentName(
                                    inst.getContext().getPackageName(),
                                    "dev.oderyn.ctrldesk.SyntheticSpeechService$IgnoresSource");
                    s.start(android.speech.SpeechRecognizer.createSpeechRecognizer(ctx, service));
                });
        try {
            assertTrue(rejected.await(7, java.util.concurrent.TimeUnit.SECONDS));
            assertFalse(
                    "claims Korean support but ignores the supplied audio: recording-only fallback",
                    live.get());
        } finally {
            inst.runOnMainSync(() -> holder.get().close());
        }
    }

    @Test
    public void microphoneDeniedStillAllowsPrivateNotes() {
        assumeTrue("denied".equals(InstrumentationRegistry.getArguments().getString("mic")));
        assumeTrue(
                ctx.checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                        != PackageManager.PERMISSION_GRANTED);
        launch();
        assertTrue(shown("녹음 시작"));
        assertEquals(0, files.clips().length);
        click("녹음 시작");
        final UiAutomation automation = inst.getUiAutomation();
        waitFor(
                "permission denial or system permission dialog",
                () -> {
                    if (shown("마이크 권한이 필요해요. 직접 메모는 계속 쓸 수 있어요.")) return true;
                    AccessibilityNodeInfo root = automation.getRootInActiveWindow();
                    if (root == null) return false;
                    for (String text :
                            new String[] {"Don’t allow", "Don't allow", "Deny", "허용 안 함", "거부"}) {
                        for (AccessibilityNodeInfo n : root.findAccessibilityNodeInfosByText(text))
                            if (n.isClickable()
                                    && n.performAction(AccessibilityNodeInfo.ACTION_CLICK))
                                return true;
                    }
                    return false;
                });
        waitFor(
                "handwritten notes available after denial",
                () -> shown("마이크 권한이 필요해요. 직접 메모는 계속 쓸 수 있어요."));
        scene.onActivity(a -> editor(a.getWindow().getDecorView(), "직접 메모").setText("권한 거부 뒤 수기"));
        click("회의록 저장");
        scene.recreate();
        assertTrue(shown("권한 거부 뒤 수기"));
        assertEquals(0, files.clips().length);
    }

    private boolean keepsDisplayAwake() {
        AtomicBoolean held = new AtomicBoolean();
        scene.onActivity(
                a ->
                        held.set(
                                (a.getWindow().getAttributes().flags
                                                & android.view.WindowManager.LayoutParams
                                                        .FLAG_KEEP_SCREEN_ON)
                                        != 0));
        return held.get();
    }

    private void emulatorDisplay(String command) throws Exception {
        try (android.os.ParcelFileDescriptor.AutoCloseInputStream result =
                new android.os.ParcelFileDescriptor.AutoCloseInputStream(
                        inst.getUiAutomation().executeShellCommand(command))) {
            byte[] ignored = new byte[128];
            while (result.read(ignored) != -1) {}
        }
    }

    @Test
    public void realVirtualMicStopsWhenDisplayLeavesAndNeverRestartsOnRotation() throws Exception {
        assumeTrue("granted".equals(InstrumentationRegistry.getArguments().getString("mic")));
        assumeTrue(
                ctx.checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                        == PackageManager.PERMISSION_GRANTED);
        launch();
        assertFalse("idle meeting page respects screen timeout", keepsDisplayAwake());
        click("녹음 시작");
        waitFor("real recorder must start on the simulator", () -> shown("녹음 중지"));
        assertTrue("only the active capture keeps its own window on", keepsDisplayAwake());
        if (android.os.Build.VERSION.SDK_INT < 33)
            assertTrue(shown("녹음 중 · 한국어 실시간 전사를 사용할 수 없어 직접 메모로 기록합니다."));
        SystemClock.sleep(1100);
        scene.recreate();
        waitFor("rotation finishes the old WAV", () -> files.clips().length == 1);
        assertTrue(shown("녹음 시작"));
        assertFalse(keepsDisplayAwake());
        File clip = files.clips()[0];
        assertTrue(clip.length() > 44);
        long size = clip.length();
        SystemClock.sleep(300);
        assertEquals(size, clip.length());
        click("녹음 시작");
        waitFor("second explicit start", () -> shown("녹음 중지"));
        assertTrue(keepsDisplayAwake());
        SystemClock.sleep(900);
        click("녹음 중지");
        waitFor("explicit stop saves second file", () -> files.clips().length == 2);
        assertTrue(shown("녹음 시작"));
        assertFalse(keepsDisplayAwake());

        if (!ctx.getSystemService(android.app.KeyguardManager.class).isDeviceSecure()) {
            click("녹음 시작");
            waitFor("active before manual screen lock", () -> shown("녹음 중지"));
            SystemClock.sleep(650);
            assertTrue(keepsDisplayAwake());
            try {
                emulatorDisplay("input keyevent KEYCODE_SLEEP");
                waitFor(
                        "power key stops recording despite the keep-on flag",
                        () -> files.clips().length == 3);
            } finally {
                emulatorDisplay("input keyevent KEYCODE_WAKEUP");
                emulatorDisplay("wm dismiss-keyguard");
            }
            waitFor("return from lock stays idle", () -> shown("녹음 시작"));
            assertFalse(keepsDisplayAwake());
            assertTrue(files.clips()[0].length() > 44);
        }
    }
}
