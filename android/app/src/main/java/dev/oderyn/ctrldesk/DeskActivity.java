package dev.oderyn.ctrldesk;

import android.app.Activity;
import android.app.AlertDialog;
import android.appwidget.AppWidgetManager;
import android.content.ClipData;
import android.content.ClipboardManager;
import android.content.ComponentName;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.PersistableBundle;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextUtils;
import android.view.Gravity;
import android.view.View;
import android.view.WindowInsets;
import android.view.inputmethod.EditorInfo;
import android.widget.CheckBox;
import android.widget.EditText;
import android.widget.LinearLayout;
import android.widget.PopupMenu;
import android.widget.ScrollView;
import android.widget.TextView;
import android.widget.Toast;

import java.time.LocalDate;
import java.time.YearMonth;
import java.time.format.DateTimeFormatter;
import java.time.temporal.WeekFields;
import java.util.ArrayList;
import java.util.List;
import java.util.Locale;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

public final class DeskActivity extends Activity {
    private static final int PAPER = 0xFFFAF9F6,
            INK = 0xFF172D27,
            MUTED = 0xFF53655F,
            HAIR = 0xFFCBD4CD,
            TEAL = 0xFF116052,
            PALE = 0xFFE3F2E9,
            RED = 0xFFAB4939,
            BLUE = 0xFF3D627F,
            WHITE = 0xFFFFFFFF;
    private static final Pattern TIMED = Pattern.compile("^(\\d{1,2}):(\\d{2})\\s+(.+)$");
    private DeskStore store;
    private LocalDate day = LocalDate.now();
    private boolean notes, active, connecting;
    private String draft = "";
    private DeskStore.AddressChange verifying;
    private AlertDialog addressDialog;
    private AlertDialog memoDialog;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final Runnable poll =
            new Runnable() {
                @Override
                public void run() {
                    if (active) {
                        sync();
                        main.postDelayed(this, 15_000);
                    }
                }
            };
    private ScrollView scroll;
    private LinearLayout root, body;
    private final Runnable updates =
            () -> {
                if (active) render(true);
            };

    @Override
    protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        store = DeskStore.get(this);
        try {
            draft = store.draft();
        } catch (Exception ex) {
            message("메모 초안을 읽을 수 없어요.");
        }
        if (saved != null) {
            try {
                day = LocalDate.parse(saved.getString("day", ""));
            } catch (RuntimeException ignored) {
            }
            notes = saved.getBoolean("notes");
        }
        getWindow()
                .getDecorView()
                .setSystemUiVisibility(
                        View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
                                | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        render(false);
        acceptIntent(getIntent());
    }

    @Override
    protected void onNewIntent(Intent intent) {
        super.onNewIntent(intent);
        setIntent(intent);
        acceptIntent(intent);
    }

    @Override
    protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putString("day", day.toString());
        out.putBoolean("notes", notes);
    }

    @Override
    protected void onStart() {
        super.onStart();
        active = true;
        SyncEngine.addObserver(updates);
        render(true);
        if (store.paired()) {
            SyncJob.schedule(this);
            sync();
        }
        main.postDelayed(poll, 15_000);
    }

    @Override
    protected void onStop() {
        active = false;
        main.removeCallbacks(poll);
        SyncEngine.removeObserver(updates);
        super.onStop();
    }

    @Override
    protected void onDestroy() {
        cancelVerification();
        super.onDestroy();
    }

    private void saveDraft(String value) {
        if (draft.equals(value)) return;
        try {
            store.draft(value);
            draft = value;
        } catch (Exception ex) {
            draft = value;
            message("이 기기에 초안을 저장할 수 없어요.");
        }
    }

    private void acceptIntent(Intent intent) {
        if (intent == null) return;
        Uri uri = intent.getData();
        CharSequence shared =
                Intent.ACTION_SEND.equals(intent.getAction())
                                && "text/plain".equals(intent.getType())
                        ? intent.getCharSequenceExtra(Intent.EXTRA_TEXT)
                        : null;
        intent.setData(null);
        intent.removeExtra(Intent.EXTRA_TEXT);
        if (shared != null) {
            if (shared.length() <= 2048
                    && shared.toString()
                            .trim()
                            .toLowerCase(Locale.ROOT)
                            .startsWith("ctrldesk://")) {
                try {
                    handleLink(PairEndpoint.parse(shared.toString()));
                } catch (Exception e) {
                    message("PC 연결 링크를 확인하세요.");
                }
                return;
            }
            if (shared.length() > 4000) {
                message("공유할 텍스트는 4,000자까지 선택하세요.");
                return;
            }
            if (memoDialog != null) memoDialog.dismiss();
            saveDraft(shared.toString());
            notes = true;
            render(false);
            compose();
            return;
        }
        if (uri == null) return;
        if ("ctrldesk".equalsIgnoreCase(uri.getScheme())) {
            try {
                handleLink(PairEndpoint.parse(uri.toString()));
            } catch (Exception e) {
                message("PC 연결 링크를 확인하세요.");
            }
        } else if ("ctrldesk-local".equals(uri.getScheme()) && "day".equals(uri.getHost())) {
            try {
                select(LocalDate.parse(uri.getLastPathSegment()));
            } catch (RuntimeException ignored) {
            }
        }
    }

    private int dp(float value) {
        return Math.round(value * getResources().getDisplayMetrics().density);
    }

    private GradientDrawable surface(int color, int radius, int border) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color);
        bg.setCornerRadius(dp(radius));
        if (border != 0) bg.setStroke(dp(1), border);
        return bg;
    }

    private TextView text(String s, float sp, int color, boolean bold) {
        TextView v = new TextView(this);
        v.setText(s);
        v.setTextSize(sp);
        v.setTextColor(color);
        if (bold) v.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        v.setGravity(Gravity.CENTER_VERTICAL);
        v.setIncludeFontPadding(false);
        return v;
    }

    private TextView action(String label, String desc, int color, Runnable fn) {
        TextView t = text(label, 14, color, true);
        t.setGravity(Gravity.CENTER);
        t.setPadding(dp(8), 0, dp(8), 0);
        t.setMinHeight(dp(44));
        t.setMinWidth(dp(42));
        t.setContentDescription(desc);
        t.setFocusable(true);
        t.setOnClickListener(v -> fn.run());
        return t;
    }

    private LinearLayout column() {
        LinearLayout l = new LinearLayout(this);
        l.setOrientation(LinearLayout.VERTICAL);
        return l;
    }

    private LinearLayout row() {
        LinearLayout l = new LinearLayout(this);
        l.setGravity(Gravity.CENTER_VERTICAL);
        return l;
    }

    private void pad(View v, int l, int t, int r, int b) {
        v.setPadding(dp(l), dp(t), dp(r), dp(b));
    }

    private void grow(LinearLayout l, View v) {
        l.addView(v, new LinearLayout.LayoutParams(0, -2, 1));
    }

    private void line(LinearLayout l) {
        View v = new View(this);
        v.setBackgroundColor(HAIR);
        l.addView(v, -1, dp(1));
    }

    private void button(LinearLayout l, String label, boolean primary, Runnable fn) {
        TextView b = action(label, label, primary ? WHITE : TEAL, fn);
        b.setBackground(surface(primary ? TEAL : PALE, 10, 0));
        l.addView(b);
    }

    private void info(LinearLayout l, String s) {
        TextView t = text(s, 13, MUTED, false);
        pad(t, 0, 8, 0, 8);
        l.addView(t);
    }

    private void message(String s) {
        Toast.makeText(this, s, Toast.LENGTH_LONG).show();
    }

    private boolean alive() {
        return !isFinishing() && !isDestroyed();
    }

    private void sync() {
        if (store.paired()) SyncEngine.request(this, YearMonth.from(day), null);
    }

    private void change() {
        render(true);
        CalendarWidget.refreshAll(this);
        sync();
    }

    private void select(LocalDate next) {
        boolean changed = !YearMonth.from(day).equals(YearMonth.from(next));
        day = next;
        notes = false;
        render(false);
        if (changed) sync();
    }

    private void render(boolean preserve) {
        int y = preserve && scroll != null ? scroll.getScrollY() : 0;
        root = column();
        root.setBackgroundColor(PAPER);
        setContentView(root);
        if (Build.VERSION.SDK_INT >= 30)
            root.setOnApplyWindowInsetsListener(
                    (v, insets) -> {
                        android.graphics.Insets bars =
                                insets.getInsets(
                                        WindowInsets.Type.systemBars()
                                                | WindowInsets.Type.displayCutout()
                                                | WindowInsets.Type.ime());
                        v.setPadding(bars.left, bars.top, bars.right, bars.bottom);
                        return insets;
                    });
        LinearLayout top = row();
        pad(top, 16, 3, 6, 3);
        root.addView(top, -1, -2);
        TextView brand = text("CtrlDesk", 17, INK, true);
        grow(top, brand);
        TextView cal =
                action(
                        "달력",
                        "업무 달력",
                        notes ? MUTED : TEAL,
                        () -> {
                            notes = false;
                            render(false);
                        });
        TextView inbox =
                action(
                        "받은 메모",
                        "기기 간 받은 메모",
                        notes ? TEAL : MUTED,
                        () -> {
                            notes = true;
                            render(false);
                            sync();
                        });
        (notes ? inbox : cal).setBackground(surface(PALE, 10, 0));
        top.addView(cal);
        top.addView(inbox);
        TextView more = action("⋯", "더 보기", INK, () -> {});
        more.setTextSize(22);
        more.setOnClickListener(v -> menu(more));
        top.addView(more);
        line(root);
        scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        body = column();
        pad(body, 14, 8, 14, 24);
        scroll.addView(body);
        Agenda a;
        try {
            a = store.view(YearMonth.from(day));
        } catch (Exception e) {
            a = new Agenda();
            a.status = "이 기기의 저장소를 읽을 수 없어요.";
        }
        if (notes) notesPage(a);
        else calendarPage(a);
        if (y > 0) {
            ScrollView target = scroll;
            target.post(() -> target.scrollTo(0, y));
        }
    }

    private void menu(View anchor) {
        PopupMenu menu = new PopupMenu(this, anchor);
        List<String> items = new ArrayList<>();
        items.add("명함첩");
        if (store.paired()) items.add("PC 주소 변경");
        items.add(store.paired() ? "PC 다시 인증" : "PC 연결");
        if (store.paired()) items.add("지금 동기화");
        items.add("홈 화면 위젯 추가");
        if (!store.paired()) items.add(store.demo() ? "예시 닫기" : "예시 달력 보기");
        if (store.paired()) items.add("이 기기에서 연결 해제");
        for (String item : items) menu.getMenu().add(item);
        menu.setOnMenuItemClickListener(
                item -> {
                    String s = item.getTitle().toString();
                    if (s.equals("명함첩")) startActivity(new Intent(this,CardBookActivity.class));
                      else if (s.equals("PC 주소 변경")) linkInput(true);
                    else if (s.contains("인증") || s.equals("PC 연결")) linkInput();
                    else if (s.equals("지금 동기화")) {
                        sync();
                        message("동기화를 요청했어요.");
                    } else if (s.contains("위젯")) pinWidget();
                    else if (s.startsWith("예시")) {
                        store.demo(!store.demo());
                        notes = false;
                        render(false);
                        CalendarWidget.refreshAll(this);
                    } else unlink();
                    return true;
                });
        menu.show();
    }

    private void pinWidget() {
        AppWidgetManager mgr = AppWidgetManager.getInstance(this);
        ComponentName provider = new ComponentName(this, CalendarWidget.class);
        if (mgr.isRequestPinAppWidgetSupported() && mgr.requestPinAppWidget(provider, null, null))
            return;
        message("홈 화면을 길게 누른 뒤 위젯에서 CtrlDesk 업무 달력을 선택하세요.");
    }

    private void unlink() {
        int count = store.pendingCount();
        new AlertDialog.Builder(this)
                .setTitle("PC 연결을 해제할까요?")
                .setMessage(
                        "이 기기의 일정 사본과 받은 메모를 지웁니다."
                                + (count == 0 ? "" : " 처리 중인 변경 " + count + "건도 삭제됩니다."))
                .setNegativeButton("취소", null)
                .setPositiveButton(
                        "연결 해제",
                        (d, w) -> {
                            store.unlink();
                            draft = "";
                            cancelVerification();
                            SyncJob.schedule(this);
                            change();
                        })
                .show();
    }

    private void linkInput() {
        linkInput(false);
    }

    private void linkInput(boolean changingAddress) {
        EditText field = new EditText(this);
        field.setSingleLine();
        field.setHint(changingAddress ? "ctrldesk://reconnect?…" : "ctrldesk://pair?…");
        field.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        field.setInputType(
                InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_VISIBLE_PASSWORD);
        AlertDialog dialog =
                new AlertDialog.Builder(this)
                        .setTitle(changingAddress ? "PC 주소 변경" : "PC 연결 링크")
                        .setMessage(
                                changingAddress
                                        ? "집이나 사무실의 같은 네트워크에서 Windows CtrlDesk의 주소 변경 링크를 붙여넣으세요."
                                        : "같은 네트워크에서 Windows CtrlDesk의 기기 연결 링크를 붙여넣으세요.")
                        .setView(field)
                        .setNegativeButton("취소", null)
                        .setPositiveButton("확인", null)
                        .create();
        dialog.setOnShowListener(
                ignored ->
                        dialog.getButton(AlertDialog.BUTTON_POSITIVE)
                                .setOnClickListener(
                                        v -> {
                                            try {
                                                PairEndpoint pc =
                                                        PairEndpoint.parse(
                                                                field.getText().toString());
                                                if (changingAddress && !pc.reconnect) {
                                                    field.setError("Windows의 주소 변경 링크를 붙여넣으세요.");
                                                    return;
                                                }
                                                field.setText("");
                                                dialog.dismiss();
                                                handleLink(pc);
                                            } catch (Exception e) {
                                                field.setError("CtrlDesk에서 발급한 연결 링크를 입력하세요.");
                                            }
                                        }));
        dialog.show();
    }

    private void handleLink(PairEndpoint pc) {
        cancelVerification();
        if (addressDialog != null) {
            addressDialog.dismiss();
            addressDialog = null;
        }
        if (pc.reconnect) confirmAddress(pc);
        else confirmPair(pc);
    }

    private void cancelVerification() {
        if (verifying != null) {
            store.cancelAddress(verifying);
            verifying = null;
        }
    }

    private void confirmAddress(PairEndpoint pc) {
        if (!store.paired()) {
            message("먼저 이 PC에서 기기 연결 링크를 발급해 등록하세요.");
            return;
        }
        if (!store.pin().equals(pc.pin)) {
            message("기존에 등록한 PC와 인증서 지문이 다릅니다.");
            return;
        }
        String current;
        try {
            current = store.session().pc.address();
        } catch (Exception e) {
            message("기존 PC 연결을 확인할 수 없어요.");
            return;
        }
        addressDialog =
                new AlertDialog.Builder(this)
                        .setTitle("PC 주소를 바꿀까요?")
                        .setMessage(
                                "현재  "
                                        + current
                                        + "\n새 주소  "
                                        + pc.address()
                                        + "\n\n등록한 PC인지 먼저 확인한 뒤 전송 대기를 이어갑니다.")
                        .setNegativeButton("취소", null)
                        .setPositiveButton("주소 확인", (d, w) -> verifyAddress(pc))
                        .show();
    }

    private void verifyAddress(PairEndpoint pc) {
        try {
            final DeskStore.AddressChange change = store.prepareAddress(pc);
            verifying = change;
            AlertDialog progress =
                    new AlertDialog.Builder(this)
                            .setTitle("등록한 PC 확인 중")
                            .setMessage(pc.address())
                            .setNegativeButton("취소", (d, w) -> cancelVerification())
                            .create();
            progress.setOnCancelListener(d -> cancelVerification());
            addressDialog = progress;
            progress.show();
            SyncEngine.reconnect(
                    this,
                    change,
                    YearMonth.from(day),
                    error -> {
                        if (!alive() || verifying != change) return;
                        verifying = null;
                        progress.dismiss();
                        addressDialog = null;
                        render(true);
                        message(error.isEmpty() ? "PC 주소를 변경했어요." : error);
                    });
        } catch (Exception e) {
            message("기기 등록과 새 주소를 다시 확인하세요.");
        }
    }

    private void confirmPair(PairEndpoint pc) {
        if (connecting) return;
        if (store.paired() && !store.pin().equals(pc.pin)) {
            message("다른 PC에 연결하려면 현재 PC 연결을 먼저 해제하세요.");
            return;
        }
        new AlertDialog.Builder(this)
                .setTitle(store.paired() ? "이 기기를 다시 등록할까요?" : "이 PC에 연결할까요?")
                .setMessage(
                        pc.host
                                + " · "
                                + pc.port
                                + "\n인증서 "
                                + pc.pin.substring(0, 16)
                                + (store.paired()
                                        ? "…\n\n"
                                              + "다시 등록하면 새 수신함을 사용합니다. IP만 바뀌었다면 Windows의 주소 변경 링크를"
                                              + " 여세요."
                                        : "…\n\n직접 사용 중인 PC에서 표시한 링크인지 확인하세요."))
                .setNegativeButton("취소", null)
                .setPositiveButton(
                        "연결",
                        (d, w) -> {
                            connecting = true;
                            render(true);
                            SyncEngine.pair(
                                    this,
                                    pc,
                                    YearMonth.from(day),
                                    error -> {
                                        connecting = false;
                                        if (!alive()) return;
                                        render(true);
                                        message(error.isEmpty() ? "PC를 연결했어요." : error);
                                        if (error.isEmpty() && notes && !draft.isEmpty()) compose();
                                    });
                        })
                .show();
    }

    private void status(Agenda a) {
        if (!store.paired()) {
            LinearLayout link = row();
            pad(link, 0, 2, 0, 8);
            grow(
                    link,
                    text(
                            connecting ? "PC에 연결 중…" : a.demo ? "가상 일정 미리보기" : "Windows와 일정·메모 동기화",
                            13,
                            MUTED,
                            false));
            button(
                    link,
                    connecting ? "연결 중" : "PC 연결",
                    true,
                    () -> {
                        if (!connecting) linkInput();
                    });
            body.addView(link);
            return;
        }
        String s =
                a.status.isEmpty()
                        ? (a.updated > 0
                                ? "마지막 동기화 " + CalendarWidget.time(a.updated)
                                : "이 달의 일정 수신 대기")
                        : a.status;
        if (a.waiting > 0) s += " · 전송 대기 " + a.waiting + "건";
        String zone = Agenda.zoneNotice(a.zone, java.time.ZoneId.systemDefault(), java.time.Instant.now());
        if (!zone.isEmpty()) s += " · " + zone;
        if (a.problems > 0) {
            TextView problem =
                    action("전송 확인 필요 " + a.problems + "건", "동기화 문제 확인", RED, this::issues);
            body.addView(problem);
        }
        info(body, s);
    }

    private void issues() {
        StringBuilder lines = new StringBuilder();
        try {
            for (DeskStore.Op op : store.operations())
                if (op.state.equals("issue")) {
                    String title = op.body.optString("title", "");
                    if (op.type.equals("send")) title = op.body.optString("text", "");
                    lines.append("• ").append(title.isEmpty() ? "기기 간 메모" : title).append('\n');
                }
        } catch (Exception e) {
            message("대기열을 읽을 수 없어요.");
            return;
        }
        new AlertDialog.Builder(this)
                .setTitle("PC에 반영하지 못한 변경")
                .setMessage(
                        lines
                                + "\n"
                                + "PC에서 이미 변경했거나 기기 인증·전송 기한이 바뀐 항목입니다. 현재 PC 상태를 확인하고 필요한 항목을 다시"
                                + " 입력하세요.")
                .setNegativeButton("닫기", null)
                .setPositiveButton(
                        "확인한 항목 지우기",
                        (d, w) -> {
                            store.clearIssues();
                            change();
                        })
                .show();
    }

    private void calendarPage(Agenda a) {
        LinearLayout heading = row();
        body.addView(heading);
        YearMonth month = YearMonth.from(day);
        TextView title = text(month.getYear() + "년 " + month.getMonthValue() + "월", 27, INK, true);
        grow(heading, title);
        heading.addView(action("‹", "지난달", INK, () -> select(day.minusMonths(1))));
        heading.addView(action("오늘", "오늘로 이동", TEAL, () -> select(LocalDate.now())));
        heading.addView(action("›", "다음 달", INK, () -> select(day.plusMonths(1))));
        status(a);
        LinearLayout labels = row();
        body.addView(labels);
        for (int i = 0; i < 7; i++) {
            TextView t = text(Agenda.DAYS[i], 12, i == 6 ? RED : MUTED, false);
            pad(t, 4, 4, 0, 5);
            grow(labels, t);
        }
        line(body);
        LocalDate date = Agenda.first(month), last = Agenda.last(month), today = LocalDate.now();
        int cellHeight = getResources().getConfiguration().screenHeightDp < 650 ? 44 : 54;
        while (!date.isAfter(last)) {
            LinearLayout week = row();
            body.addView(week, -1, dp(cellHeight));
            for (int i = 0; i < 7; i++, date = date.plusDays(1)) {
                LocalDate cellDay = date;
                boolean selected = cellDay.equals(day),
                        thisMonth = month.equals(YearMonth.from(cellDay));
                LinearLayout cell = column();
                pad(cell, 3, 3, 2, 2);
                week.addView(cell, new LinearLayout.LayoutParams(0, -1, 1));
                if (selected) cell.setBackground(surface(PALE, 7, TEAL));
                else if (cellDay.equals(today)) cell.setBackground(surface(PALE, 7, 0));
                int color = !thisMonth ? 0xFF75817C : i == 6 ? RED : i == 5 ? BLUE : INK;
                TextView number =
                        text(
                                Integer.toString(cellDay.getDayOfMonth()),
                                14,
                                color,
                                selected || cellDay.equals(today));
                cell.addView(number);
                List<Agenda.Entry> events = a.on(cellDay);
                List<Agenda.Task> tasks = a.due(cellDay);
                List<String> titles = new ArrayList<>();
                for (Agenda.Entry e : events) titles.add(e.title);
                for (Agenda.Task t : tasks) titles.add(t.title);
                if (!titles.isEmpty()) {
                    boolean meeting = !events.isEmpty() && "meeting".equals(events.get(0).kind);
                    int entryColor = events.isEmpty() ? 0xFF765321 : meeting ? TEAL : BLUE;
                    TextView entry = text(titles.get(0), 10, entryColor, true);
                    entry.setSingleLine();
                    entry.setEllipsize(TextUtils.TruncateAt.END);
                    pad(entry, 0, 2, 0, 0);
                    cell.addView(entry);
                }
                if (titles.size() > 1 && cellHeight > 44)
                    cell.addView(text("+" + (titles.size() - 1), 9, MUTED, false));
                cell.setSelected(selected);
                cell.setFocusable(true);
                cell.setContentDescription(
                        cellDay
                                + " "
                                + titles.size()
                                + "건 "
                                + (titles.isEmpty() ? "" : titles.get(0)));
                cell.setOnClickListener(v -> select(cellDay));
            }
            line(body);
        }
        LinearLayout dhead = row();
        pad(dhead, 0, 12, 0, 4);
        body.addView(dhead);
        TextView dateText =
                text(
                        day.format(DateTimeFormatter.ofPattern("M월 d일 EEEE", Locale.KOREA)),
                        21,
                        INK,
                        true);
        grow(dhead, dateText);
        dhead.addView(text(day.get(WeekFields.ISO.weekOfWeekBasedYear()) + "주", 12, MUTED, false));
        if (store.paired())
            dhead.addView(action("＋ 추가", "선택한 날짜에 일정 또는 할 일 추가", TEAL, this::addEntry));
        List<Agenda.Entry> events = a.on(day);
        List<Agenda.Task> due = a.due(day);
        if (events.isEmpty() && due.isEmpty()) info(body, "이 날짜에 등록한 일정과 할 일이 없어요.");
        for (Agenda.Entry e : events) {
            LinearLayout entry = row();
            pad(entry, 0, 6, 0, 6);
            body.addView(entry);
            String clock = e.day.equals(day) ? (e.time.isEmpty() ? "종일" : e.time) : "계속";
            TextView time = text(clock, 13, TEAL, true);
            entry.addView(time, dp(54), -2);
            LinearLayout detail = column();
            grow(entry, detail);
            detail.addView(text(e.title, 16, INK, true));
            detail.addView(
                    text(
                            e.pending ? "전송 대기" : "meeting".equals(e.kind) ? "회의" : "일정",
                            12,
                            MUTED,
                            false));
            entry.setFocusable(true);
            entry.setOnClickListener(v -> details(e));
        }
        for (Agenda.Task task : due) taskRow(task, a.demo);
        List<Agenda.Task> undated = new ArrayList<>();
        for (Agenda.Task task : a.tasks) if (task.due == null && !task.done) undated.add(task);
        if (!undated.isEmpty()) {
            TextView h = text("날짜 미지정 할 일", 15, INK, true);
            pad(h, 0, 15, 0, 3);
            body.addView(h);
            for (Agenda.Task task : undated) taskRow(task, a.demo);
        }
        if (!store.paired() && !a.demo) {
            body.addView(
                    action(
                            "가상 일정으로 미리보기",
                            "가상 일정으로 달력 미리보기",
                            TEAL,
                            () -> {
                                store.demo(true);
                                change();
                            }));
        }
    }

    private void taskRow(Agenda.Task t, boolean demo) {
        CheckBox check = new CheckBox(this);
        check.setText(t.title + (t.pending ? " · 전송 대기" : ""));
        check.setTextColor(t.done ? MUTED : INK);
        check.setTextSize(15);
        check.setChecked(t.done);
        check.setMinHeight(dp(43));
        check.setButtonTintList(ColorStateList.valueOf(TEAL));
        if (t.done) check.setPaintFlags(check.getPaintFlags() | Paint.STRIKE_THRU_TEXT_FLAG);
        check.setEnabled(!t.pending && !demo);
        body.addView(check);
        check.setOnClickListener(
                v -> {
                    try {
                        store.toggle(t);
                        change();
                    } catch (Exception e) {
                        check.setChecked(t.done);
                        message("변경 사항을 저장할 수 없어요.");
                    }
                });
    }

    private void details(Agenda.Entry e) {
        String range =
                e.day
                        + (e.last.equals(e.day) ? "" : " ~ " + e.last)
                        + " · "
                        + (e.time.isEmpty() ? "종일" : e.time + (e.end.isEmpty() ? "" : "–" + e.end));
        AlertDialog.Builder dialog =
                new AlertDialog.Builder(this)
                        .setTitle(e.title)
                        .setMessage(range)
                        .setNegativeButton("닫기", null);
        if ("meeting".equals(e.kind)) {
            String pc = store.paired() ? store.pin() : "demo:" + e.day;
            dialog.setNeutralButton("녹음·회의록", (d, w) -> startActivity(MeetingRecorderActivity.open(this, e, pc)));
        }
        if (store.paired())
            dialog.setPositiveButton(
                    "PC에 메모 보내기",
                    (d, w) -> {
                        notes = true;
                        saveDraft(e.title + "\n" + range + "\n");
                        render(false);
                        compose();
                    });
        dialog.show();
    }

    private void addEntry() {
        if (!store.paired()) {
            linkInput();
            return;
        }
        final int[] type = {0};
        LinearLayout block = column();
        pad(block, 20, 4, 20, 0);
        EditText input = new EditText(this);
        input.setSingleLine();
        input.setInputType(InputType.TYPE_CLASS_TEXT);
        input.setHint("09:30 설비 회의");
        input.setFilters(new InputFilter[] {new InputFilter.LengthFilter(206)});
        block.addView(input);
        AlertDialog dialog =
                new AlertDialog.Builder(this)
                        .setTitle(day.getMonthValue() + "월 " + day.getDayOfMonth() + "일에 추가")
                        .setSingleChoiceItems(
                                new String[] {"일정", "할 일"},
                                0,
                                (d, w) -> {
                                    type[0] = w;
                                    input.setHint(w == 0 ? "09:30 설비 회의" : "검토 도면 전달");
                                })
                        .setView(block)
                        .setNegativeButton("취소", null)
                        .setPositiveButton("저장", null)
                        .create();
        dialog.setOnShowListener(
                ignored -> {
                    Runnable save =
                            () -> {
                                String entered = input.getText().toString().trim(),
                                        title = entered,
                                        start = "";
                                if (type[0] == 0) {
                                    Matcher match = TIMED.matcher(entered);
                                    if (match.matches()) {
                                        start =
                                                String.format(
                                                        Locale.ROOT,
                                                        "%02d:%s",
                                                        Integer.parseInt(match.group(1)),
                                                        match.group(2));
                                        title = match.group(3);
                                        try {
                                            Agenda.clock(start);
                                        } catch (RuntimeException e) {
                                            input.setError("유효한 시각을 입력하세요.");
                                            return;
                                        }
                                    }
                                }
                                try {
                                    store.create(day, title, start, type[0] == 1);
                                    dialog.dismiss();
                                    change();
                                } catch (IllegalArgumentException e) {
                                    input.setError(e.getMessage());
                                } catch (Exception e) {
                                    input.setError("변경 사항을 저장할 수 없어요.");
                                }
                            };
                    dialog.getButton(AlertDialog.BUTTON_POSITIVE)
                            .setOnClickListener(v -> save.run());
                    input.setImeOptions(EditorInfo.IME_ACTION_DONE);
                    input.setOnEditorActionListener(
                            (v, id, event) -> {
                                if (id == EditorInfo.IME_ACTION_DONE) {
                                    save.run();
                                    return true;
                                }
                                return false;
                            });
                });
        dialog.show();
        input.requestFocus();
    }

    private void notesPage(Agenda a) {
        LinearLayout title = row();
        pad(title, 0, 2, 0, 5);
        body.addView(title);
        grow(title, text("받은 메모", 27, INK, true));
        button(title, draft.isEmpty() ? "PC에 보내기" : "초안 이어 쓰기", true, this::compose);
        status(a);
        line(body);
        try {
            List<DeskStore.Memo> items = store.memos();
            if (items.isEmpty()) {
                info(body, "PC에서 보낸 글이 여기에 24시간 동안 표시돼요.");
                return;
            }
            for (DeskStore.Memo m : items) {
                LinearLayout actions = row();
                pad(actions, 0, 5, 0, 0);
                grow(
                        actions,
                        text(CalendarWidget.time(m.created.toEpochMilli()), 12, MUTED, false));
                actions.addView(action("복사", "받은 메모 복사", TEAL, () -> copy(m.text)));
                actions.addView(action("삭제", "받은 메모 삭제", MUTED, () -> delete(m)));
                body.addView(actions);
                TextView content = text(m.text, 16, INK, false);
                content.setTextIsSelectable(true);
                pad(content, 0, 2, 0, 14);
                body.addView(content);
                line(body);
            }
        } catch (Exception e) {
            info(body, "받은 메모를 열 수 없어요.");
        }
    }

    private void compose() {
        if (!store.paired()) {
            linkInput();
            return;
        }
        EditText input = new EditText(this);
        input.setMinLines(3);
        input.setMaxLines(8);
        input.setGravity(Gravity.TOP | Gravity.START);
        input.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE);
        input.setHint("PC로 보낼 텍스트");
        input.setFilters(new InputFilter[] {new InputFilter.LengthFilter(4000)});
        input.setText(draft);
        input.addTextChangedListener(
                new android.text.TextWatcher() {
                    public void beforeTextChanged(
                            CharSequence s, int start, int count, int after) {}

                    public void onTextChanged(CharSequence s, int start, int before, int count) {}

                    public void afterTextChanged(android.text.Editable s) {
                        saveDraft(s.toString());
                    }
                });
        input.setSelection(input.length());
        input.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        LinearLayout block = column();
        pad(block, 20, 6, 20, 0);
        block.addView(input);
        AlertDialog d =
                new AlertDialog.Builder(this)
                        .setTitle("PC에 메모 보내기")
                        .setView(block)
                        .setNegativeButton(
                                "닫기", (dialog, w) -> saveDraft(input.getText().toString()))
                        .setPositiveButton("보내기", null)
                        .create();
        memoDialog = d;
        d.setOnDismissListener(
                dialog -> {
                    if (memoDialog == d) memoDialog = null;
                    if (alive()) render(true);
                });
        d.setOnCancelListener(dialog -> saveDraft(input.getText().toString()));
        d.setOnShowListener(
                ignore ->
                        d.getButton(AlertDialog.BUTTON_POSITIVE)
                                .setOnClickListener(
                                        v -> {
                                            try {
                                                store.sendDraft(input.getText().toString());
                                                draft = "";
                                                d.dismiss();
                                                change();
                                                message("보낼 메모를 저장했어요.");
                                            } catch (IllegalArgumentException e) {
                                                input.setError(e.getMessage());
                                            } catch (Exception e) {
                                                input.setError("메모를 저장할 수 없어요.");
                                            }
                                        }));
        d.show();
    }

    private void copy(String value) {
        ClipboardManager clipboard = getSystemService(ClipboardManager.class);
        if (clipboard == null) return;
        ClipData clip = ClipData.newPlainText("CtrlDesk", value);
        PersistableBundle extras = new PersistableBundle();
        extras.putBoolean("android.content.extra.IS_SENSITIVE", true);
        clip.getDescription().setExtras(extras);
        clipboard.setPrimaryClip(clip);
        if (Build.VERSION.SDK_INT < 33) message("메모를 복사했어요.");
    }

    private void delete(DeskStore.Memo memo) {
        new AlertDialog.Builder(this)
                .setTitle("받은 메모를 삭제할까요?")
                .setNegativeButton("취소", null)
                .setPositiveButton(
                        "삭제",
                        (d, w) -> {
                            try {
                                store.removeMemo(memo.id);
                                change();
                            } catch (Exception e) {
                                message("삭제 요청을 저장할 수 없어요.");
                            }
                        })
                .show();
    }
}
