package dev.oderyn.ctrldesk;

import android.app.PendingIntent;
import android.appwidget.AppWidgetManager;
import android.appwidget.AppWidgetProvider;
import android.content.ComponentName;
import android.content.Context;
import android.content.Intent;
import android.content.SharedPreferences;
import android.graphics.Color;
import android.net.Uri;
import android.os.Bundle;
import android.view.View;
import android.widget.RemoteViews;

import java.time.Instant;
import java.time.LocalDate;
import java.time.YearMonth;
import java.time.ZoneId;
import java.time.format.DateTimeFormatter;
import java.util.HashSet;
import java.util.List;
import java.util.Locale;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class CalendarWidget extends AppWidgetProvider {
    private static final String MOVE = "dev.oderyn.ctrldesk.WIDGET_MONTH";
    private static final ExecutorService renderer = Executors.newSingleThreadExecutor();

    private static SharedPreferences prefs(Context c) {
        return c.getSharedPreferences("widgets", Context.MODE_PRIVATE);
    }

    static Set<YearMonth> months(Context c) {
        Set<YearMonth> out = new HashSet<>();
        AppWidgetManager mgr = AppWidgetManager.getInstance(c);
        for (int id : mgr.getAppWidgetIds(new ComponentName(c, CalendarWidget.class)))
            out.add(month(c, id));
        return out;
    }

    private static YearMonth month(Context c, int id) {
        String value = prefs(c).getString("month." + id, "");
        try {
            return YearMonth.parse(value);
        } catch (RuntimeException e) {
            return YearMonth.now();
        }
    }

    static void refreshAll(Context context) {
        Context c = context.getApplicationContext();
        renderer.execute(
                () -> {
                    AppWidgetManager mgr = AppWidgetManager.getInstance(c);
                    for (int id : mgr.getAppWidgetIds(new ComponentName(c, CalendarWidget.class)))
                        draw(c, mgr, id);
                });
    }

    @Override
    public void onReceive(Context c, Intent intent) {
        if (!MOVE.equals(intent.getAction())) {
            super.onReceive(c, intent);
            return;
        }
        int id = intent.getIntExtra("widget", -1), step = intent.getIntExtra("step", 0);
        if (step != -1 && step != 1) return;
        for (int installed :
                AppWidgetManager.getInstance(c)
                        .getAppWidgetIds(new ComponentName(c, CalendarWidget.class))) {
            if (id != installed) continue;
            YearMonth next = month(c, id).plusMonths(step);
            prefs(c).edit().putString("month." + id, next.toString()).apply();
            requestDraw(c, new int[] {id});
            if (DeskStore.get(c).paired()) SyncEngine.request(c, next, null);
            break;
        }
    }

    @Override
    public void onUpdate(Context c, AppWidgetManager mgr, int[] ids) {
        requestDraw(c, ids);
        SyncJob.schedule(c);
        if (DeskStore.get(c).paired()) SyncEngine.request(c, YearMonth.now(), null);
    }

    @Override
    public void onAppWidgetOptionsChanged(Context c, AppWidgetManager mgr, int id, Bundle options) {
        requestDraw(c, new int[] {id});
    }

    @Override
    public void onDeleted(Context c, int[] ids) {
        SharedPreferences.Editor edit = prefs(c).edit();
        for (int id : ids) edit.remove("month." + id);
        edit.apply();
    }

    private void requestDraw(Context c, int[] ids) {
        PendingResult result = goAsync();
        Context app = c.getApplicationContext();
        renderer.execute(
                () -> {
                    try {
                        for (int id : ids) draw(app, AppWidgetManager.getInstance(app), id);
                    } finally {
                        if (result != null) result.finish();
                    }
                });
    }

    static PendingIntent open(Context c, LocalDate day) {
        Intent i =
                new Intent(c, DeskActivity.class)
                        .setAction(Intent.ACTION_VIEW)
                        .setData(Uri.parse("ctrldesk-local://day/" + day))
                        .addFlags(Intent.FLAG_ACTIVITY_CLEAR_TOP | Intent.FLAG_ACTIVITY_SINGLE_TOP);
        return PendingIntent.getActivity(
                c, 0, i, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
    }

    private static PendingIntent move(Context c, int id, int step) {
        Intent i =
                new Intent(c, CalendarWidget.class)
                        .setAction(MOVE)
                        .setData(Uri.parse("ctrldesk-local://widget/" + id + "/" + step))
                        .putExtra("widget", id)
                        .putExtra("step", step);
        return PendingIntent.getBroadcast(
                c, 0, i, PendingIntent.FLAG_IMMUTABLE | PendingIntent.FLAG_UPDATE_CURRENT);
    }

    static RemoteViews layout(Context c, int id, int height, YearMonth month, Agenda agenda) {
        String pkg = c.getPackageName();
        RemoteViews widget = new RemoteViews(pkg, R.layout.widget);
        widget.setTextViewText(
                R.id.widget_title, month.getYear() + "년 " + month.getMonthValue() + "월");
        widget.setOnClickPendingIntent(
                R.id.widget_title,
                open(c, month.equals(YearMonth.now()) ? LocalDate.now() : month.atDay(1)));
        widget.setOnClickPendingIntent(R.id.widget_prev, move(c, id, -1));
        widget.setOnClickPendingIntent(R.id.widget_next, move(c, id, 1));
        widget.removeAllViews(R.id.widget_days);
        RemoteViews headings = new RemoteViews(pkg, R.layout.widget_labels);
        for (String label : Agenda.DAYS) {
            RemoteViews day = new RemoteViews(pkg, R.layout.widget_day);
            day.setTextViewText(R.id.widget_date, label);
            day.setTextColor(R.id.widget_date, Color.rgb(186, 204, 195));
            day.setViewVisibility(R.id.widget_event, View.GONE);
            headings.addView(R.id.widget_week, day);
        }
        widget.addView(R.id.widget_days, headings);
        LocalDate today = LocalDate.now(), date = Agenda.first(month), last = Agenda.last(month);
        boolean compact = height > 0 && height < 172;
        if (compact) {
            LocalDate anchor = month.equals(YearMonth.now()) ? today : month.atDay(1);
            date = anchor.minusDays(anchor.getDayOfWeek().getValue() - 1);
            last = date.plusDays(6);
        }
        while (!date.isAfter(last)) {
            RemoteViews week = new RemoteViews(pkg, R.layout.widget_week);
            for (int i = 0; i < 7; i++, date = date.plusDays(1)) {
                RemoteViews cell = new RemoteViews(pkg, R.layout.widget_day);
                List<Agenda.Entry> events = agenda.on(date);
                List<Agenda.Task> tasks = agenda.due(date);
                String first =
                        events.isEmpty()
                                ? (tasks.isEmpty() ? "" : tasks.get(0).title)
                                : events.get(0).title;
                int count = events.size() + tasks.size();
                boolean showTitle = compact || height == 0 || height >= 235;
                cell.setTextViewText(
                        R.id.widget_date,
                        date.getDayOfMonth() + (!showTitle && count > 0 ? " •" : ""));
                cell.setTextViewText(R.id.widget_event, first);
                if (count > 1 && height >= 290) {
                    cell.setTextViewText(R.id.widget_more, "+" + (count - 1));
                    cell.setViewVisibility(R.id.widget_more, View.VISIBLE);
                }
                cell.setViewVisibility(
                        R.id.widget_event,
                        showTitle && !first.isEmpty() ? View.VISIBLE : View.GONE);
                int color =
                        date.equals(today)
                                ? 0xFFB9F5D6
                                : !YearMonth.from(date).equals(month)
                                        ? 0xFF98A9A3
                                        : i == 6 ? 0xFFFFB5A5 : 0xFFFAF9F6;
                cell.setTextColor(R.id.widget_date, color);
                if (date.equals(today))
                    cell.setInt(R.id.widget_cell, "setBackgroundColor", 0x77517F68);
                cell.setContentDescription(R.id.widget_cell, date + ", " + count + "건 " + first);
                cell.setOnClickPendingIntent(R.id.widget_cell, open(c, date));
                week.addView(R.id.widget_week, cell);
            }
            widget.addView(R.id.widget_days, week);
        }
        String status;
        if (agenda.demo) status = "예시 달력";
        else if (!DeskStore.get(c).paired()) status = "CtrlDesk를 열어 PC 연결";
        else if (!agenda.status.isEmpty())
            status = agenda.updated == 0 ? "오프라인 · PC 연결 확인" : "오프라인 · " + time(agenda.updated);
        else if (agenda.updated == 0) status = "이 달의 일정을 기다리는 중";
        else status = "동기화 " + time(agenda.updated);
        if (agenda.waiting > 0) status += " · 전송 대기 " + agenda.waiting;
        if (agenda.problems > 0) status += " · 확인 필요 " + agenda.problems;
        widget.setTextViewText(R.id.widget_status, status);
        widget.setOnClickPendingIntent(
                R.id.widget_status,
                open(c, month.equals(YearMonth.now()) ? today : month.atDay(1)));
        return widget;
    }

    static String time(long epoch) {
        return DateTimeFormatter.ofPattern("M/d HH:mm", Locale.KOREA)
                .format(Instant.ofEpochMilli(epoch).atZone(ZoneId.systemDefault()));
    }

    private static void draw(Context c, AppWidgetManager mgr, int id) {
        YearMonth month = month(c, id);
        Agenda agenda;
        try {
            agenda = DeskStore.get(c).view(month);
        } catch (Exception e) {
            agenda = new Agenda();
            agenda.status = "저장한 일정을 읽을 수 없어요.";
        }
        Bundle opts = mgr.getAppWidgetOptions(id);
        int height = opts.getInt(AppWidgetManager.OPTION_APPWIDGET_MIN_HEIGHT, 0);
        mgr.updateAppWidget(id, layout(c, id, height, month, agenda));
    }
}
