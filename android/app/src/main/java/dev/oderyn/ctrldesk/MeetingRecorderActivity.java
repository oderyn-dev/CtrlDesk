package dev.oderyn.ctrldesk;

import static android.view.WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON;

import android.Manifest;
import android.app.Activity;
import android.app.AlertDialog;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.content.res.ColorStateList;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.RippleDrawable;
import android.media.MediaPlayer;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.text.Editable;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.widget.Button;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.TextView;

import java.io.File;
import java.time.LocalDate;
import java.time.YearMonth;
import java.time.format.DateTimeFormatter;
import java.util.ArrayList;
import java.util.Date;
import java.util.Locale;

public final class MeetingRecorderActivity extends Activity {
    private static final int MIC_PERMISSION = 74;
    private static final int INK = 0xff172d27, TEAL = 0xff116052, MUTED = 0xff53655f;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable persist = () -> saveNotes(false);
    private MeetingFiles files;
    private DeskStore store;
    private String pc, meetingName;
    private LocalDate day;
    private EditText transcript, discussion, decisions, actions, memo;
    private Button extract;
    private boolean discussionEdited;
    private TextView status, partial, elapsed;
    private long began;
    private Button record;
    private LinearLayout recordings;
    private MeetingSpeech speech;
    private MeetingCapture capture;
    private MediaPlayer player;
    private File playing;
    private boolean resumed, permissionIntent, preparing, finalizing, loading, dirty;
    private int generation;
    private String lastFinal = "";
    private final Runnable tick =
            new Runnable() {
                @Override
                public void run() {
                    if (!resumed || capture == null || finalizing) return;
                    long sec = (android.os.SystemClock.elapsedRealtime() - began) / 1000;
                    elapsed.setText(String.format(Locale.ROOT, "%d:%02d", sec / 60, sec % 60));
                    main.postDelayed(this, 1000);
                }
            };

    static Intent open(Activity owner, Agenda.Entry event, String pc) {
        return new Intent(owner, MeetingRecorderActivity.class)
                .putExtra("meeting", event.id)
                .putExtra("title", event.title)
                .putExtra("day", event.day.toString())
                .putExtra("pc", pc);
    }

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        store = DeskStore.get(this);
        try {
            Intent intent = getIntent();
            pc = intent.getStringExtra("pc");
            meetingName = intent.getStringExtra("title");
            String id = intent.getStringExtra("meeting");
            day = LocalDate.parse(intent.getStringExtra("day"));
            if (pc == null
                    || meetingName == null
                    || id == null
                    || id.isEmpty()
                    || id.length() > 1024
                    || !(pc.equals(store.pin()) && store.paired()
                            || pc.equals("demo:" + day) && store.demo()))
                throw new IllegalArgumentException();
            files = new MeetingFiles(getNoBackupFilesDir(), pc, id);
            build(files.read());
        } catch (Exception unavailable) {
            TextView warning = label("이 기기의 회의 기록을 열 수 없어요. 달력에서 회의를 다시 선택하세요.", 16, INK);
            warning.setPadding(dp(20), dp(40), dp(20), dp(20));
            setContentView(warning);
        }
    }

    private int dp(int value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private TextView label(String value, int size, int color) {
        TextView t = new TextView(this);
        t.setText(value);
        t.setTextSize(size);
        t.setTextColor(color);
        return t;
    }

    private void heading(LinearLayout root, String value) {
        TextView t = label(value, 16, INK);
        t.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        t.setPadding(0, dp(18), 0, dp(3));
        root.addView(t);
    }

    private Button button(String name, Runnable action) {
        Button b = new Button(this, null, android.R.attr.borderlessButtonStyle);
        b.setText(name);
        b.setTextSize(15);
        b.setTextColor(TEAL);
        b.setAllCaps(false);
        b.setMinWidth(dp(48));
        b.setMinHeight(dp(48));
        b.setPadding(dp(10), 0, dp(10), 0);
        b.setOnClickListener(v -> action.run());
        return b;
    }

    private void recordButton(String text, int color) {
        GradientDrawable fill = new GradientDrawable();
        fill.setColor(color);
        fill.setCornerRadius(dp(8));
        record.setBackground(new RippleDrawable(ColorStateList.valueOf(0x36ffffff), fill, null));
        record.setTextColor(0xffffffff);
        record.setText(text);
    }

    private EditText field(LinearLayout root, String name, String value) {
        heading(root, name);
        EditText edit = new EditText(this);
        edit.setTextColor(INK);
        edit.setTextSize(16);
        edit.setInputType(
                android.text.InputType.TYPE_CLASS_TEXT
                        | android.text.InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        edit.setGravity(Gravity.TOP | Gravity.START);
        edit.setMinHeight(dp(48));
        edit.setMaxLines(7);
        edit.setBackgroundTintList(
                new ColorStateList(
                        new int[][] {new int[] {android.R.attr.state_focused}, new int[] {}},
                        new int[] {TEAL, 0xffaebcb5}));
        edit.setSaveEnabled(false);
        edit.setContentDescription(name);
        edit.setText(value);
        root.addView(edit);
        edit.addTextChangedListener(
                new TextWatcher() {
                    public void beforeTextChanged(
                            CharSequence s, int start, int count, int after) {}

                    public void onTextChanged(CharSequence s, int start, int before, int count) {
                        if (loading) return;
                        if (edit == discussion) {
                            discussionEdited = true;
                            if (extract != null) extract.setVisibility(View.VISIBLE);
                        }
                        dirty = true;
                        main.removeCallbacks(persist);
                        main.postDelayed(persist, 350);
                    }

                    public void afterTextChanged(Editable e) {}
                });
        return edit;
    }

    private void build(MeetingFiles.Notes n) {
        ScrollView scroll = new ScrollView(this);
        scroll.setFitsSystemWindows(true);
        LinearLayout body = new LinearLayout(this);
        body.setOrientation(LinearLayout.VERTICAL);
        body.setPadding(dp(18), dp(12), dp(18), dp(28));
        body.setFocusableInTouchMode(true);
        body.setBackgroundColor(0xfffaf9f6);
        scroll.addView(body);
        setContentView(scroll);
        LinearLayout nav = new LinearLayout(this);
        nav.setGravity(Gravity.CENTER_VERTICAL);
        body.addView(nav);
        nav.addView(button("‹ 달력", this::finish));
        TextView date =
                label(
                        day.format(DateTimeFormatter.ofPattern("yyyy년 M월 d일 EEEE", Locale.KOREA)),
                        14,
                        MUTED);
        date.setPadding(dp(10), 0, 0, 0);
        nav.addView(date);
        TextView title = label(meetingName, 25, INK);
        title.setTypeface(Typeface.DEFAULT, Typeface.BOLD);
        title.setPadding(0, dp(8), 0, dp(8));
        body.addView(title);
        record = button("녹음 시작", this::toggleRecording);
        recordButton("녹음 시작", TEAL);
        body.addView(record);
        elapsed = label("", 20, TEAL);
        elapsed.setTypeface(Typeface.MONOSPACE);
        elapsed.setVisibility(View.GONE);
        body.addView(elapsed);
        status = label("이 화면에서 녹음합니다. 참여자에게 먼저 알려주세요.", 14, MUTED);
        status.setPadding(0, dp(6), 0, 0);
        body.addView(status);
        partial = label("", 14, TEAL);
        partial.setVisibility(View.GONE);
        body.addView(partial);
        recordings = new LinearLayout(this);
        recordings.setOrientation(LinearLayout.VERTICAL);
        body.addView(recordings);
        discussionEdited = n.discussionEdited;
        discussion = field(body, "주요 논의", n.discussion);
        body.addView(label("기기 내 발췌 · 확정된 발화에서 최대 3문장", 12, MUTED));
        extract =
                button(
                        "원문에서 다시 발췌",
                        () -> {
                            discussionEdited = false;
                            extract.setVisibility(View.GONE);
                            dirty = true;
                            saveNotes(false);
                        });
        extract.setVisibility(discussionEdited ? View.VISIBLE : View.GONE);
        body.addView(extract);
        decisions = field(body, "결정 사항", n.decisions);
        actions = field(body, "후속 할 일", n.actions);
        body.addView(label("결정·실행을 명시한 문장만 발췌", 12, MUTED));
        transcript = field(body, "전사", n.transcript);
        body.addView(label("기기 내 한국어 전사 · 확정 문장만 저장", 12, MUTED));
        memo = field(body, "직접 메모", n.memo);
        LinearLayout buttons = new LinearLayout(this);
        body.addView(buttons);
        buttons.addView(button("회의록 저장", () -> saveNotes(true)));
        if (store.paired() && pc.equals(store.pin()))
            buttons.addView(button("선택한 글 PC로", this::chooseText));
        renderClips();
        body.requestFocus();
    }

    private MeetingFiles.Notes notes() {
        MeetingFiles.Notes n = new MeetingFiles.Notes();
        n.transcript = transcript.getText().toString();
        n.discussion = discussion.getText().toString();
        n.discussionEdited = discussionEdited;
        n.decisions = decisions.getText().toString();
        n.actions = actions.getText().toString();
        n.memo = memo.getText().toString();
        return n;
    }

    private boolean saveNotes(boolean showStatus) {
        if (transcript == null) return true;
        try {
            if (dirty) {
                MeetingFiles.Notes n = notes();
                if (!discussionEdited) {
                    n.discussion = MeetingHighlights.extract(n.transcript);
                    if (!n.discussion.contentEquals(discussion.getText())) {
                        loading = true;
                        try {
                            discussion.setText(n.discussion);
                        } finally {
                            loading = false;
                        }
                    }
                }
                files.save(n);
                dirty = false;
            }
            if (showStatus) status.setText("이 기기에 회의록을 저장했어요.");
            return true;
        } catch (Exception e) {
            status.setText("회의록을 저장하지 못했어요. 공간을 확보하고 다시 저장하세요.");
            return false;
        }
    }

    private void toggleRecording() {
        if (preparing || capture != null) {
            halt(false, null);
            return;
        }
        if (checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                != PackageManager.PERMISSION_GRANTED) {
            permissionIntent = true;
            requestPermissions(new String[] {Manifest.permission.RECORD_AUDIO}, MIC_PERMISSION);
        } else prepare();
    }

    @Override
    public void onRequestPermissionsResult(int code, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(code, permissions, grants);
        if (code != MIC_PERMISSION || !permissionIntent) return;
        if (grants.length == 0 || grants[0] != PackageManager.PERMISSION_GRANTED) {
            permissionIntent = false;
            status.setText("마이크 권한이 필요해요. 직접 메모는 계속 쓸 수 있어요.");
            return;
        }
        if (resumed) {
            permissionIntent = false;
            prepare();
        }
    }

    private void prepare() {
        if (!resumed || preparing || capture != null) return;
        stopPlayback();
        if (speech != null) speech.close();
        preparing = true;
        lastFinal = "";
        int token = ++generation;
        status.setText("녹음 준비 중 · 기기 내 한국어 전사 확인");
        record.setText("준비 취소");
        if (Build.VERSION.SDK_INT < 33) {
            startMic(token, false);
            return;
        }
        speech =
                new MeetingSpeech(
                        this,
                        new MeetingSpeech.Listener() {
                            public void ready(boolean live) {
                                if (token != generation || !preparing || !resumed) return;
                                // Let a service that rejected audio injection release its resources
                                // before opening our mic.
                                main.postDelayed(() -> startMic(token, live), live ? 0 : 160);
                            }

                            public void text(String words, boolean confirmed) {
                                if (token == generation && resumed)
                                    recognitionText(words, confirmed);
                            }

                            public void unavailable() {
                                if (token == generation
                                        && resumed
                                        && capture != null
                                        && !finalizing) {
                                    partial.setVisibility(View.GONE);
                                    status.setText("녹음 중 · 실시간 전사가 중단됐어요. 직접 메모할 수 있어요.");
                                }
                            }
                        });
        speech.start();
    }

    void recognitionText(String words, boolean confirmed) {
        if (!confirmed) {
            partial.setText(words);
            partial.setVisibility(View.VISIBLE);
            return;
        }
        partial.setVisibility(View.GONE);
        if (words.isEmpty() || words.equals(lastFinal)) return;
        lastFinal = words;
        MeetingFiles.Notes n = notes();
        MeetingFiles.classify(n, words);
        loading = true;
        try {
            transcript.append((transcript.length() == 0 ? "" : "\n") + words);
            if (!n.decisions.contentEquals(decisions.getText())) decisions.setText(n.decisions);
            if (!n.actions.contentEquals(actions.getText())) actions.setText(n.actions);
        } finally {
            loading = false;
        }
        dirty = true;
        saveNotes(false);
    }

    private void startMic(int token, boolean live) {
        if (token != generation || !preparing || !resumed) return;
        preparing = false;
        if (!live && speech != null) {
            speech.close();
            speech = null;
        }
        try {
            capture =
                    new MeetingCapture(
                            this,
                            files,
                            live ? speech : null,
                            message -> {
                                if (token != generation || isDestroyed()) return;
                                getWindow().clearFlags(FLAG_KEEP_SCREEN_ON);
                                capture = null;
                                finalizing = false;
                                main.removeCallbacks(tick);
                                elapsed.setVisibility(View.GONE);
                                if (speech != null) speech.finishInput();
                                partial.setVisibility(View.GONE);
                                record.setEnabled(true);
                                recordButton("녹음 시작", TEAL);
                                status.setText(message);
                                renderClips();
                            });
            capture.start();
            getWindow().addFlags(FLAG_KEEP_SCREEN_ON);
            began = android.os.SystemClock.elapsedRealtime();
            elapsed.setVisibility(View.VISIBLE);
            tick.run();
            recordButton("녹음 중지", 0xff974637);
            status.setText(
                    live ? "녹음 중 · 기기 내 한국어 전사" : "녹음 중 · 한국어 실시간 전사를 사용할 수 없어 직접 메모로 기록합니다.");
        } catch (Exception error) {
            getWindow().clearFlags(FLAG_KEEP_SCREEN_ON);
            if (speech != null) speech.close();
            capture = null;
            record.setText("녹음 시작");
            record.setEnabled(true);
            status.setText(
                    error instanceof java.io.IOException
                            ? error.getMessage()
                            : "녹음을 시작하지 못했어요. 마이크 권한, 통화 상태와 저장 공간을 확인하세요.");
        }
    }

    private void halt(boolean leaving, String why) {
        getWindow().clearFlags(FLAG_KEEP_SCREEN_ON);
        if (leaving && speech != null) {
            speech.close();
            speech = null;
        }
        if (preparing) {
            preparing = false;
            generation++;
            if (speech != null) {
                speech.close();
                speech = null;
            }
            record.setText("녹음 시작");
            status.setText("녹음 준비를 취소했어요.");
        }
        if (capture != null && !finalizing) {
            finalizing = true;
            main.removeCallbacks(tick);
            elapsed.setVisibility(View.GONE);
            record.setEnabled(false);
            record.setText("저장 중…");
            capture.stop(why);
            if (speech != null) speech.finishInput();
        }
    }

    private void renderClips() {
        if (recordings == null) return;
        recordings.removeAllViews();
        java.text.DateFormat clock = new java.text.SimpleDateFormat("M/d HH:mm", Locale.KOREA);
        for (File clip : files.clips()) {
            LinearLayout row = new LinearLayout(this);
            row.setGravity(Gravity.CENTER_VERTICAL);
            recordings.addView(row);
            long seconds = Math.max(0, clip.length() - 44) / (MeetingFiles.RATE * 2L);
            String length = String.format(Locale.ROOT, "%d:%02d", seconds / 60, seconds % 60);
            TextView name =
                    label(clock.format(new Date(clip.lastModified())) + "  ·  " + length, 14, INK);
            row.addView(name, new LinearLayout.LayoutParams(0, -2, 1));
            row.addView(button(clip.equals(playing) ? "멈춤" : "듣기", () -> play(clip)));
            row.addView(
                    button(
                            "삭제",
                            () ->
                                    new AlertDialog.Builder(this)
                                            .setTitle("이 녹음 파일을 삭제할까요?")
                                            .setNegativeButton("취소", null)
                                            .setPositiveButton(
                                                    "삭제",
                                                    (d, w) -> {
                                                        if (clip.equals(playing)) stopPlayback();
                                                        if (!files.delete(clip))
                                                            status.setText("녹음 파일을 삭제할 수 없어요.");
                                                        renderClips();
                                                    })
                                            .show()));
        }
    }

    private void play(File clip) {
        boolean stop = clip.equals(playing);
        stopPlayback();
        if (stop || capture != null || preparing) {
            renderClips();
            return;
        }
        MediaPlayer next = new MediaPlayer();
        player = next;
        playing = clip;
        try {
            next.setDataSource(clip.getAbsolutePath());
            next.setOnPreparedListener(
                    p -> {
                        if (resumed && player == p) p.start();
                    });
            next.setOnCompletionListener(
                    p -> {
                        if (player == p) {
                            stopPlayback();
                            renderClips();
                        }
                    });
            next.setOnErrorListener(
                    (p, w, e) -> {
                        if (player == p) {
                            stopPlayback();
                            renderClips();
                            status.setText("녹음을 재생할 수 없어요.");
                        }
                        return true;
                    });
            next.prepareAsync();
            renderClips();
        } catch (Exception e) {
            stopPlayback();
            renderClips();
            status.setText("녹음을 재생할 수 없어요.");
        }
    }

    private void stopPlayback() {
        if (player != null) {
            MediaPlayer old = player;
            player = null;
            old.release();
        }
        playing = null;
    }

    private void chooseText() {
        if (!store.paired() || !pc.equals(store.pin())) {
            status.setText("이 회의의 Windows PC 연결을 확인하세요.");
            return;
        }
        ArrayList<String> names = new ArrayList<>(), values = new ArrayList<>();
        for (EditText field : new EditText[] {discussion, decisions, actions, memo, transcript}) {
            int a = field.getSelectionStart(), b = field.getSelectionEnd();
            if (field.hasFocus() && a >= 0 && b >= 0 && a != b) {
                preview(field.getText().subSequence(Math.min(a, b), Math.max(a, b)).toString());
                return;
            }
            if (field.length() > 0) {
                names.add(field.getContentDescription().toString());
                values.add(field.getText().toString());
            }
        }
        if (names.isEmpty()) {
            status.setText("보낼 문장을 먼저 적거나 선택하세요.");
            return;
        }
        new AlertDialog.Builder(this)
                .setTitle("PC로 보낼 글")
                .setItems(names.toArray(new String[0]), (d, w) -> preview(values.get(w)))
                .setNegativeButton("취소", null)
                .show();
    }

    private void preview(String value) {
        EditText input = new EditText(this);
        input.setMinLines(3);
        input.setMaxLines(8);
        input.setText(value);
        AlertDialog dialog =
                new AlertDialog.Builder(this)
                        .setTitle("이 글을 Windows PC에 보낼까요?")
                        .setView(input)
                        .setNegativeButton("취소", null)
                        .setPositiveButton("보내기", null)
                        .create();
        dialog.setOnShowListener(
                v ->
                        dialog.getButton(AlertDialog.BUTTON_POSITIVE)
                                .setOnClickListener(
                                        b -> {
                                            String text = input.getText().toString().trim();
                                            if (text.isEmpty() || text.length() > 4000) {
                                                input.setError("1~4,000자로 선택하세요.");
                                                return;
                                            }
                                            try {
                                                synchronized (store) {
                                                    if (!store.paired() || !pc.equals(store.pin()))
                                                        throw new IllegalStateException();
                                                    store.sendMemo(text);
                                                }
                                                SyncEngine.request(this, YearMonth.from(day), null);
                                                dialog.dismiss();
                                                status.setText("선택한 글을 PC 전송함에 넣었어요.");
                                            } catch (Exception e) {
                                                input.setError("PC 연결과 저장 상태를 확인하세요.");
                                            }
                                        }));
        dialog.show();
    }

    @Override
    protected void onResume() {
        super.onResume();
        resumed = true;
        if (transcript == null) return;
        if (permissionIntent
                && checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                        == PackageManager.PERMISSION_GRANTED) {
            permissionIntent = false;
            prepare();
        }
        renderClips();
        main.postDelayed(
                () -> {
                    if (resumed && !isDestroyed()) renderClips();
                },
                600);
    }

    @Override
    public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (!focused && resumed && (preparing || capture != null) && !finalizing)
            halt(true, "다른 화면이 열려 녹음을 저장했어요.");
    }

    @Override
    protected void onPause() {
        resumed = false;
        stopPlayback();
        halt(true, "화면을 벗어나 지금까지의 녹음을 저장했어요.");
        main.removeCallbacks(persist);
        saveNotes(false);
        super.onPause();
    }

    @Override
    protected void onStop() {
        permissionIntent = false;
        super.onStop();
    }

    @Override
    protected void onDestroy() {
        main.removeCallbacksAndMessages(null);
        if (speech != null) speech.close();
        super.onDestroy();
    }
}
