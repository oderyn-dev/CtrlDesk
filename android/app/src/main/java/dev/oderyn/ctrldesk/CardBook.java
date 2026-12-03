package dev.oderyn.ctrldesk;

import android.content.ContentValues;
import android.content.Context;
import android.database.Cursor;
import android.database.sqlite.SQLiteDatabase;
import android.database.sqlite.SQLiteOpenHelper;

import java.io.File;
import java.util.ArrayList;
import java.util.List;

final class CardBook extends SQLiteOpenHelper {
    private static final String FIELDS =
            "id,rev,name,company,role,phone,email,note,recognized,(photo IS NOT NULL)";

    CardBook(Context context) {
        super(
                context,
                new File(context.getNoBackupFilesDir(), "business-cards.db").getAbsolutePath(),
                null,
                1);
    }

    @Override
    public void onCreate(SQLiteDatabase db) {
        db.execSQL(
                "CREATE TABLE cards (id TEXT PRIMARY KEY, rev INTEGER NOT NULL, name TEXT NOT NULL,"
                    + " company TEXT NOT NULL, role TEXT NOT NULL, phone TEXT NOT NULL, email TEXT"
                    + " NOT NULL, note TEXT NOT NULL, recognized TEXT NOT NULL, photo BLOB)");
    }

    @Override
    public void onUpgrade(SQLiteDatabase db, int oldVersion, int newVersion) {
        throw new IllegalStateException("지원하지 않는 명함첩 버전입니다.");
    }

    private static CardContact from(Cursor c) {
        CardContact entry = new CardContact();
        entry.id = c.getString(0);
        entry.revision = c.getLong(1);
        entry.name = c.getString(2);
        entry.company = c.getString(3);
        entry.role = c.getString(4);
        entry.phone = c.getString(5);
        entry.email = c.getString(6);
        entry.note = c.getString(7);
        entry.recognized = c.getString(8);
        entry.hasPhoto = c.getInt(9) != 0;
        return entry;
    }

    List<CardContact> list() {
        List<CardContact> items = new ArrayList<>();
        // OCR paragraphs and full photos stay out of the list cursor.
        String fields = FIELDS.replace("note,recognized,", "note,'',");
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery(
                                "SELECT "
                                        + fields
                                        + " FROM cards ORDER BY CASE WHEN name='' THEN company ELSE"
                                        + " name END COLLATE LOCALIZED, id",
                                null)) {
            while (c.moveToNext()) items.add(from(c));
        }
        return items;
    }

    CardContact get(String id) {
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery(
                                "SELECT " + FIELDS + " FROM cards WHERE id=?", new String[] {id})) {
            return c.moveToFirst() ? from(c) : null;
        }
    }

    byte[] photo(String id) {
        try (Cursor c =
                getReadableDatabase()
                        .rawQuery("SELECT photo FROM cards WHERE id=?", new String[] {id})) {
            return c.moveToFirst() && !c.isNull(0) ? c.getBlob(0) : null;
        }
    }

    void save(CardContact entry, byte[] replacement) {
        ContentValues v = new ContentValues();
        v.put("name", entry.name);
        v.put("company", entry.company);
        v.put("role", entry.role);
        v.put("phone", entry.phone);
        v.put("email", entry.email);
        v.put("note", entry.note);
        v.put("recognized", entry.recognized);
        v.put("rev", entry.revision + 1);
        if (replacement != null) v.put("photo", replacement);
        if (entry.revision == 0) {
            v.put("id", entry.id);
            getWritableDatabase().insertOrThrow("cards", null, v);
        } else if (getWritableDatabase()
                        .update(
                                "cards",
                                v,
                                "id=? AND rev=?",
                                new String[] {entry.id, Long.toString(entry.revision)})
                != 1) {
            throw new IllegalStateException("명함이 바뀌었습니다. 목록에서 다시 열어 주세요.");
        }
        entry.revision++;
        if (replacement != null) entry.hasPhoto = true;
    }

    boolean remove(CardContact card) {
        return getWritableDatabase()
                        .delete(
                                "cards",
                                "id=? AND rev=?",
                                new String[] {card.id, Long.toString(card.revision)})
                == 1;
    }
}
