package dev.oderyn.ctrldesk;

import android.content.Context;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;

import org.json.JSONObject;

import java.time.LocalDate;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.LinkedHashSet;
import java.util.List;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

import javax.net.ssl.SSLException;

final class SyncEngine {
    private static final Handler main = new Handler(Looper.getMainLooper());
    private static final java.util.concurrent.CopyOnWriteArraySet<Runnable> observers =
            new java.util.concurrent.CopyOnWriteArraySet<>();

    static void addObserver(Runnable action) {
        observers.add(action);
    }

    static void removeObserver(Runnable action) {
        observers.remove(action);
    }

    private static final ExecutorService worker = Executors.newSingleThreadExecutor();
    private static final LinkedHashSet<YearMonth> requested = new LinkedHashSet<>();
    private static final List<Runnable> listeners = new ArrayList<>();
    private static boolean scheduled;

    interface PairResult {
        void finish(String error);
    }

    private static final ExecutorService verifier = Executors.newFixedThreadPool(2);

    static void reconnect(
            Context ctx, DeskStore.AddressChange change, YearMonth month, PairResult callback) {
        Context c = ctx.getApplicationContext();
        DeskStore store = DeskStore.get(c);
        verifier.execute(
                () -> {
                    String message = "";
                    try {
                        if (!store.isCurrent(change)) return;
                        // The certificate pin comes from the stored pairing. The link may only
                        // supply an address.
                        PairEndpoint target =
                                new PairEndpoint(
                                        change.next.host,
                                        change.next.port,
                                        change.previous.pc.pin,
                                        "");
                        new DeskApi(target).verifyDevice(change.previous.token);
                    } catch (Exception e) {
                        if (e instanceof DeskApi.Rejected
                                && (((DeskApi.Rejected) e).status == 401
                                        || ((DeskApi.Rejected) e).status == 403)) {
                            message = "PC에서 이 기기의 등록을 확인할 수 없어요. 기존 연결과 전송 대기는 보관했어요.";
                        } else if (e instanceof DeskApi.Rejected
                                && ((DeskApi.Rejected) e).status == 404) {
                            message = "Windows CtrlDesk를 1.8.20 이상으로 업데이트하세요.";
                        } else message = failure(e, false);
                    }
                    final String checked = message;
                    main.post(
                            () -> {
                                // Apply the result on the same event queue that handles Cancel and
                                // Back.
                                if (!store.isCurrent(change)) return;
                                String error = checked;
                                if (error.isEmpty()) {
                                    try {
                                        if (!store.applyAddress(change)) return;
                                        request(c, month, null);
                                    } catch (Exception e) {
                                        error = "새 PC 주소를 이 기기에 저장할 수 없어요.";
                                    }
                                }
                                if (!error.isEmpty()) store.cancelAddress(change);
                                callback.finish(error);
                            });
                });
    }

    static void pair(Context ctx, PairEndpoint pc, YearMonth month, PairResult callback) {
        Context c = ctx.getApplicationContext();
        DeskStore store = DeskStore.get(c);
        long generation = store.beginRegistration();
        worker.execute(
                () -> {
                    String error = "";
                    try {
                        if (store.paired() && !store.pin().equals(pc.pin)) {
                            error = "이전에 연결한 PC를 먼저 해제하세요.";
                        } else {
                            DeskApi api = new DeskApi(pc);
                            String device = "Android · " + Build.MODEL;
                            JSONObject body =
                                    new JSONObject()
                                            .put("code", pc.code)
                                            .put(
                                                    "name",
                                                    device.substring(
                                                            0, Math.min(48, device.length())));
                            String token =
                                    api.call("POST", "/v1/pair", null, body).getString("token");
                            if (store.bindIfCurrent(generation, pc, token)) {
                                SyncJob.schedule(c);
                                request(c, month, null);
                            } else error = "다른 연결 요청이 먼저 적용되었어요.";
                        }
                    } catch (Exception problem) {
                        error = failure(problem, true);
                    }
                    final String message = error;
                    main.post(() -> callback.finish(message));
                });
    }

    static void request(Context ctx, YearMonth month, Runnable finished) {
        Context c = ctx.getApplicationContext();
        synchronized (requested) {
            requested.add(month);
            if (finished != null) listeners.add(finished);
            if (scheduled) return;
            scheduled = true;
        }
        worker.execute(
                () -> {
                    while (true) {
                        LinkedHashSet<YearMonth> months;
                        synchronized (requested) {
                            if (requested.isEmpty()) {
                                scheduled = false;
                                for (Runnable done : listeners) main.post(done);
                                listeners.clear();
                                break;
                            }
                            months = new LinkedHashSet<>(requested);
                            requested.clear();
                        }
                        synchronize(c, months);
                        changed(c);
                    }
                });
    }

    static void changed(Context c) {
        main.post(
                () -> {
                    for (Runnable observer : observers) observer.run();
                });
        CalendarWidget.refreshAll(c);
    }

    private static void synchronize(Context c, LinkedHashSet<YearMonth> months) {
        DeskStore s = DeskStore.get(c);
        DeskStore.Session session = null;
        try {
            session = s.session();
            if (session == null) return;
            DeskApi api = new DeskApi(session.pc);
            boolean delayed = false;
            for (DeskStore.Op op : s.operations()) {
                if (!s.same(session.route)) return;
                if (op.type.equals("entry") && !op.state.equals("issue")) {
                    months.add(YearMonth.from(LocalDate.parse(op.body.getString("day"))));
                }
                if (!op.state.equals("waiting")) continue;
                try {
                    transmit(api, s, session, op);
                } catch (DeskApi.Rejected e) {
                    if (e.status != 429) throw e;
                    delayed = true;
                }
            }
            months.add(YearMonth.now());
            months.addAll(CalendarWidget.months(c));
            for (YearMonth month : months) {
                if (!s.same(session.route)) return;
                s.storeMonth(
                        session.route,
                        month,
                        api.agenda(Agenda.first(month), Agenda.last(month), session.token));
            }
            if (!s.same(session.route)) return;
            s.storeMemos(
                    session.route,
                    api.call("GET", "/v1/handoffs", session.token, null).getJSONArray("items"));
            s.notice(session.route, delayed ? "전송이 지연되고 있어요. PC에서 받은 메모를 정리하거나 잠시 후 확인하세요." : "");
        } catch (Exception e) {
            if (session != null) s.notice(session.route, failure(e, false));
        }
    }

    private static void transmit(
            DeskApi api, DeskStore s, DeskStore.Session session, DeskStore.Op op) throws Exception {
        String method = "POST", path;
        JSONObject body = op.body;
        switch (op.type) {
            case "entry":
                path = "/v1/entries";
                break;
            case "toggle":
                method = "PUT";
                path = DeskApi.taskPath(body.getString("task"));
                body =
                        new JSONObject()
                                .put("done", body.getBoolean("done"))
                                .put("stamp", body.getString("stamp"));
                break;
            case "send":
                if (System.currentTimeMillis() - op.created >= DeskStore.DAY) {
                    s.mark(session.route, op.id, "issue");
                    return;
                }
                path = "/v1/handoffs";
                break;
            case "remove":
                method = "DELETE";
                path = "/v1/handoffs/" + java.util.UUID.fromString(body.getString("id"));
                body = null;
                break;
            default:
                s.mark(session.route, op.id, "issue");
                return;
        }
        try {
            if (!api.call(method, path, session.token, body).getBoolean("ok"))
                throw new java.io.IOException("Not acknowledged");
            if (op.type.equals("entry") || op.type.equals("toggle"))
                s.mark(session.route, op.id, "sent");
            else s.drop(session.route, op.id);
        } catch (DeskApi.Rejected e) {
            if (e.status == 404 && op.type.equals("remove")) s.drop(session.route, op.id);
            else if (e.status == 400
                    || e.status == 404
                    || e.status == 409
                    || e.status == 413
                    || e.status == 422) s.mark(session.route, op.id, "issue");
            else throw e;
        }
    }

    private static String failure(Exception error, boolean pair) {
        if (error instanceof DeskApi.Rejected) {
            int status = ((DeskApi.Rejected) error).status;
            if (status == 401 || status == 403 || status == 410)
                return pair ? "연결 링크가 만료되었어요. PC에서 새 링크를 발급하세요." : "PC 인증이 만료되었어요. 새 연결 링크를 입력하세요.";
            if (status == 429) return "잠시 후 다시 동기화하세요.";
        }
        if (error instanceof SSLException) return "PC 인증서를 확인할 수 없어요. PC에서 새 연결 링크를 확인하세요.";
        if (error instanceof org.json.JSONException)
            return "PC 응답 형식이 달라요. 두 기기의 CtrlDesk 버전을 확인하세요.";
        return "PC에 닿지 않아요. 같은 네트워크에서 PC 연결 상태를 확인하세요.";
    }
}
