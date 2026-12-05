package dev.oderyn.ctrldesk;

import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.database.sqlite.SQLiteOpenHelper;

import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;

import java.time.Instant;
import java.time.LocalDate;
import java.time.YearMonth;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;

final class DeskStore extends SQLiteOpenHelper {
    static final long DAY = 86_400_000L;

    static final class Session {
        final String key, route, token;
        final PairEndpoint pc;

        Session(String key, String route, PairEndpoint pc, String token) {
            this.route = route;
            this.key = key;
            this.pc = pc;
            this.token = token;
        }
    }

    static final class AddressChange {
        final Session previous;
        final PairEndpoint next;

        AddressChange(Session previous, PairEndpoint next) {
            this.previous = previous;
            this.next = next;
        }
    }

    private AddressChange pendingChange;
    private long connectionGeneration;

    synchronized long beginRegistration() {
        pendingChange = null;
        return ++connectionGeneration;
    }

    synchronized boolean bindIfCurrent(long generation, PairEndpoint pc, String token)
            throws Exception {
        if (generation != connectionGeneration) return false;
        bind(pc, token);
        return true;
    }

    static final class Op {
        final String id, type, state;
        final JSONObject body;
        final long created;

        Op(String id, String type, JSONObject body, String state, long created) {
            this.id = id;
            this.type = type;
            this.body = body;
            this.state = state;
            this.created = created;
        }
    }

    static final class Memo {
        final String id, text;
        final Instant created;

        Memo(String id, String text, Instant created) {
            this.id = id;
            this.text = text;
            this.created = created;
        }
    }

    private static DeskStore instance;

    static synchronized DeskStore get(Context c) {
        if (instance == null) instance = new DeskStore(c.getApplicationContext());
        return instance;
    }

    private DeskStore(Context c) {
        super(c, "desk-mobile.db", null, 1);
    }

    @Override
    public void onCreate(SQLiteDatabase db) {
        db.execSQL("CREATE TABLE config(k TEXT PRIMARY KEY,v TEXT NOT NULL)");
        db.execSQL(
                "CREATE TABLE months(month TEXT PRIMARY KEY,data TEXT NOT NULL,seen INTEGER NOT"
                        + " NULL)");
        db.execSQL(
                "CREATE TABLE pending(id TEXT PRIMARY KEY,kind TEXT NOT NULL,data TEXT NOT"
                        + " NULL,state TEXT NOT NULL,created INTEGER NOT NULL)");
        db.execSQL(
                "CREATE TABLE memos(id TEXT PRIMARY KEY,body TEXT NOT NULL,created INTEGER NOT"
                        + " NULL)");
    }

    @Override
    public void onUpgrade(SQLiteDatabase db, int from, int to) {
        throw new IllegalStateException("Unsupported calendar storage version");
    }

    private String cfg(String k) {
        try (Cursor c =
                getReadableDatabase()
                        .query(
                                "config",
                                new String[] {"v"},
                                "k=?",
                                new String[] {k},
                                null,
                                null,
                                null)) {
            return c.moveToFirst() ? c.getString(0) : "";
        }
    }

    private void config(String k, String v) {
        getWritableDatabase()
                .execSQL("INSERT OR REPLACE INTO config(k,v) VALUES(?,?)", new Object[] {k, v});
    }

    synchronized boolean paired() {
        return !cfg("session").isEmpty();
    }

    synchronized boolean same(String session) {
        String route = cfg("route");
        return !session.isEmpty() && session.equals(route.isEmpty() ? cfg("session") : route);
    }

    synchronized String pin() {
        return cfg("pin");
    }

    synchronized boolean demo() {
        return !paired() && "1".equals(cfg("demo"));
    }

    synchronized void demo(boolean value) {
        if (!paired()) config("demo", value ? "1" : "0");
    }

    synchronized Session session() throws Exception {
        if (!paired()) return null;
        JSONObject s = new JSONObject(Vault.read(cfg("credentials")));
        String identity = cfg("session"), route = cfg("route");
        return new Session(
                identity,
                route.isEmpty() ? identity : route,
                new PairEndpoint(s.getString("host"), s.getInt("port"), cfg("pin"), ""),
                s.getString("token"));
    }

    synchronized void bind(PairEndpoint pc, String token) throws Exception {
        if (token.isEmpty()
                || token.length() > 4096
                || token.contains("\n")
                || token.contains("\r")) throw new JSONException("Invalid authorization");
        if (paired() && !pin().equals(pc.pin))
            throw new IllegalStateException("먼저 기존 PC 연결을 해제하세요.");
        Session old = session();
        String wrapped = credentials(pc, token);
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            if (old != null && !old.token.equals(token)) {
                db.delete("memos", null, null);
                db.delete("pending", "kind='remove'", null);
                db.execSQL("UPDATE pending SET state='issue' WHERE kind='send'");
            }
            connectionGeneration++;
            String identity = UUID.randomUUID().toString();
            config("session", identity);
            config("route", identity);
            pendingChange = null;
            config("pin", pc.pin);
            config("credentials", wrapped);
            config("demo", "0");
            config("status", "");
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    private String credentials(PairEndpoint pc, String token) throws Exception {
        return Vault.seal(
                new JSONObject()
                        .put("host", pc.host)
                        .put("port", pc.port)
                        .put("token", token)
                        .toString());
    }

    synchronized AddressChange prepareAddress(PairEndpoint next) throws Exception {
        if (!next.reconnect || !paired()) throw new IllegalArgumentException("먼저 이 PC에 기기를 등록하세요.");
        if (!pin().equals(next.pin))
            throw new IllegalArgumentException("기존에 등록한 PC와 인증서 지문이 다릅니다.");
        connectionGeneration++;
        pendingChange = new AddressChange(session(), next);
        return pendingChange;
    }

    synchronized boolean isCurrent(AddressChange change) {
        return change != null && change == pendingChange && same(change.previous.route);
    }

    synchronized void cancelAddress(AddressChange change) {
        if (pendingChange == change) pendingChange = null;
    }

    synchronized boolean applyAddress(AddressChange change) throws Exception {
        if (!isCurrent(change)) return false;
        String wrapped = credentials(change.next, change.previous.token);
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            config("credentials", wrapped);
            config("route", UUID.randomUUID().toString());
            config("status", "");
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
        pendingChange = null;
        return true;
    }

    synchronized String draft() throws Exception {
        String saved = cfg("draft");
        return saved.isEmpty() ? "" : Vault.read(saved);
    }

    synchronized void draft(String text) throws Exception {
        config("draft", text.isEmpty() ? "" : Vault.seal(text));
    }

    synchronized void sendDraft(String text) throws Exception {
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            sendMemo(text);
            draft("");
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    synchronized void unlink() {
        connectionGeneration++;
        pendingChange = null;
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            for (String t : new String[] {"config", "months", "pending", "memos"})
                db.delete(t, null, null);
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    synchronized void notice(String session, String message) {
        if (same(session)) config("status", message);
    }

    synchronized String notice() {
        return cfg("status");
    }

    private void enqueue(String id, String type, JSONObject data) throws Exception {
        if (!paired()) throw new IllegalStateException("먼저 PC를 연결하세요.");
        String content = Vault.seal(data.toString());
        getWritableDatabase()
                .execSQL(
                        "INSERT INTO pending(id,kind,data,state,created) VALUES(?,?,?,'waiting',?)",
                        new Object[] {id, type, content, System.currentTimeMillis()});
    }

    synchronized void create(LocalDate day, String title, String start, boolean task)
            throws Exception {
        title = title.trim();
        if (title.isEmpty() || title.length() > 200)
            throw new IllegalArgumentException("제목은 1~200자로 입력하세요.");
        if (!task) start = Agenda.clock(start);
        String id = UUID.randomUUID().toString();
        enqueue(
                id,
                "entry",
                new JSONObject()
                        .put("id", id)
                        .put("day", day.toString())
                        .put("title", title)
                        .put("kind", task ? "task" : "event")
                        .put("start", task ? "" : start)
                        // The PC stores the time as the same instant on its own clock.
                        .put("zone", java.time.ZoneId.systemDefault().getId()));
    }

    synchronized void toggle(Agenda.Task task) throws Exception {
        if (task.pending || task.id.startsWith("pending:")) return;
        for (Op op : operations())
            if (op.type.equals("toggle") && op.body.optString("task").equals(task.id)) return;
        enqueue(
                UUID.randomUUID().toString(),
                "toggle",
                new JSONObject()
                        .put("task", task.id)
                        .put("done", !task.done)
                        .put("stamp", task.stamp)
                        .put("title", task.title));
    }

    synchronized void sendMemo(String text) throws Exception {
        text = text.trim();
        if (text.isEmpty() || text.length() > 4000)
            throw new IllegalArgumentException("메모는 1~4,000자로 입력하세요.");
        String id = UUID.randomUUID().toString();
        enqueue(id, "send", new JSONObject().put("id", id).put("text", text));
    }

    synchronized void removeMemo(String id) throws Exception {
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            enqueue(UUID.randomUUID().toString(), "remove", new JSONObject().put("id", id));
            db.delete("memos", "id=?", new String[] {id});
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    synchronized List<Op> operations() throws Exception {
        List<Op> out = new ArrayList<>();
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery(
                                "SELECT id,kind,data,state,created FROM pending ORDER BY rowid",
                                null)) {
            while (c.moveToNext())
                out.add(
                        new Op(
                                c.getString(0),
                                c.getString(1),
                                new JSONObject(Vault.read(c.getString(2))),
                                c.getString(3),
                                c.getLong(4)));
        }
        return out;
    }

    synchronized void mark(String session, String id, String state) {
        if (same(session))
            getWritableDatabase()
                    .execSQL("UPDATE pending SET state=? WHERE id=?", new Object[] {state, id});
    }

    synchronized void drop(String session, String id) {
        if (same(session)) getWritableDatabase().delete("pending", "id=?", new String[] {id});
    }

    synchronized void clearIssues() {
        getWritableDatabase().delete("pending", "state='issue'", null);
    }

    synchronized int pendingCount() {
        try (Cursor c = getReadableDatabase().rawQuery("SELECT COUNT(*) FROM pending", null)) {
            c.moveToFirst();
            return c.getInt(0);
        }
    }

    synchronized void storeMonth(String session, YearMonth month, JSONObject data)
            throws Exception {
        LocalDate first = Agenda.first(month), last = Agenda.last(month);
        Agenda.read(data, first, last);
        if (!same(session)) return;
        long now = System.currentTimeMillis();
        SQLiteDatabase db = getWritableDatabase();
        db.beginTransaction();
        try {
            config("tasks", data.getJSONArray("tasks").toString());
            db.execSQL(
                    "INSERT OR REPLACE INTO months(month,data,seen) VALUES(?,?,?)",
                    new Object[] {month.toString(), data.toString(), now});
            for (Op op : operations())
                if (op.state.equals("sent")) {
                    if (op.type.equals("entry")) {
                        LocalDate day = LocalDate.parse(op.body.getString("day"));
                        if (!day.isBefore(first) && !day.isAfter(last)) drop(session, op.id);
                    } else if (op.type.equals("toggle")) drop(session, op.id);
                }
            db.execSQL(
                    "DELETE FROM months WHERE month NOT IN (SELECT month FROM months ORDER BY seen"
                            + " DESC LIMIT 18)");
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    synchronized void storeMemos(String session, JSONArray items) throws Exception {
        if (!same(session)) return;
        SQLiteDatabase db = getWritableDatabase();
        long oldest = System.currentTimeMillis() - DAY;
        java.util.Set<String> removed = new java.util.HashSet<>();
        for (Op p : operations()) if (p.type.equals("remove")) removed.add(p.body.getString("id"));
        db.beginTransaction();
        try {
            java.util.Set<String> existing = new java.util.HashSet<>();
            try (Cursor stored = db.rawQuery("SELECT id FROM memos", null)) {
                while (stored.moveToNext()) existing.add(stored.getString(0));
            }
            for (int i = 0; i < items.length(); i++) {
                JSONObject row = items.getJSONObject(i);
                String id = Agenda.required(row, "id");
                String text = Agenda.required(row, "text");
                long stamp =
                        java.time.OffsetDateTime.parse(Agenda.required(row, "createdUtc"))
                                .toInstant()
                                .toEpochMilli();
                if (stamp >= oldest
                        && text.length() <= 4000
                        && !removed.contains(id)
                        && !existing.remove(id))
                    db.execSQL(
                            "INSERT OR REPLACE INTO memos VALUES(?,?,?)",
                            new Object[] {id, Vault.seal(text), stamp});
            }
            for (String stale : existing) db.delete("memos", "id=?", new String[] {stale});
            db.setTransactionSuccessful();
        } finally {
            db.endTransaction();
        }
    }

    synchronized List<Memo> memos() throws Exception {
        getWritableDatabase()
                .delete(
                        "memos",
                        "created<?",
                        new String[] {String.valueOf(System.currentTimeMillis() - DAY)});
        List<Memo> out = new ArrayList<>();
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery(
                                "SELECT id,body,created FROM memos ORDER BY created DESC", null)) {
            while (c.moveToNext())
                out.add(
                        new Memo(
                                c.getString(0),
                                Vault.read(c.getString(1)),
                                Instant.ofEpochMilli(c.getLong(2))));
        }
        return out;
    }

    synchronized Agenda view(YearMonth month) throws Exception {
        if (demo()) return Agenda.example(month);
        Agenda a = new Agenda();
        String latestTasks = cfg("tasks");
        try (Cursor c =
                getReadableDatabase()
                        .query(
                                "months",
                                new String[] {"data", "seen"},
                                "month=?",
                                new String[] {month.toString()},
                                null,
                                null,
                                null)) {
            boolean cached = c.moveToFirst();
            if (cached || !latestTasks.isEmpty()) {
                JSONObject view =
                        cached
                                ? new JSONObject(c.getString(0))
                                : new JSONObject()
                                        .put("version", 1)
                                        .put("from", Agenda.first(month).toString())
                                        .put("to", Agenda.last(month).toString())
                                        .put("events", new JSONArray());
                if (!latestTasks.isEmpty()) view.put("tasks", new JSONArray(latestTasks));
                a = Agenda.read(view, Agenda.first(month), Agenda.last(month));
                a.cached = cached;
                a.updated = cached ? c.getLong(1) : 0;
            }
        }
        a.status = notice();
        for (Op op : operations()) {
            if (op.state.equals("issue")) {
                a.problems++;
                continue;
            }
            a.waiting++;
            JSONObject b = op.body;
            if (op.type.equals("entry")) {
                String id = "pending:" + op.id;
                LocalDate day = LocalDate.parse(b.getString("day"));
                String title = b.getString("title");
                if (b.getString("kind").equals("task")) {
                    Agenda.Task task = new Agenda.Task(id, title, day, false, "");
                    task.pending = true;
                    a.tasks.add(task);
                } else
                    a.events.add(
                            new Agenda.Entry(
                                    id, title, day, day, b.getString("start"), "", "event", true));
            } else if (op.type.equals("toggle")) {
                for (Agenda.Task t : a.tasks)
                    if (t.id.equals(b.getString("task"))) {
                        t.done = b.getBoolean("done");
                        t.pending = true;
                    }
            }
        }
        return a;
    }
}
