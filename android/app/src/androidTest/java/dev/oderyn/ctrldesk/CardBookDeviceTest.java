package dev.oderyn.ctrldesk;

import static org.junit.Assert.*;

import android.app.Activity;
import android.app.Instrumentation;
import android.content.Context;
import android.content.ContextWrapper;
import android.content.Intent;
import android.content.IntentFilter;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.net.Uri;
import android.view.View;
import android.view.ViewGroup;
import android.widget.EditText;
import android.widget.TextView;

import androidx.core.content.FileProvider;
import androidx.test.ext.junit.runners.AndroidJUnit4;
import androidx.test.platform.app.InstrumentationRegistry;

import org.junit.Test;
import org.junit.runner.RunWith;

import java.io.File;
import java.io.FileOutputStream;
import java.util.UUID;
import java.util.concurrent.atomic.AtomicReference;
import java.util.function.BooleanSupplier;

@RunWith(AndroidJUnit4.class)
public final class CardBookDeviceTest {
    private final Instrumentation inst = InstrumentationRegistry.getInstrumentation();
    private final Context app = inst.getTargetContext();

    private File photo() throws Exception {
        File dir = new File(app.getCacheDir(), "card-capture");
        dir.mkdirs();
        File output = File.createTempFile("synthetic-card-", ".jpg", dir);
        Bitmap b = Bitmap.createBitmap(1500, 860, Bitmap.Config.ARGB_8888);
        Canvas cv = new Canvas(b);
        cv.drawColor(Color.WHITE);
        Paint p = new Paint(Paint.ANTI_ALIAS_FLAG);
        p.setColor(Color.BLACK);
        p.setTypeface(Typeface.DEFAULT);
        p.setTextSize(55);
        cv.drawText("가상전장 주식회사", 90, 132, p);
        p.setTypeface(Typeface.DEFAULT_BOLD);
        p.setTextSize(86);
        cv.drawText("박가람", 90, 294, p);
        p.setTypeface(Typeface.DEFAULT);
        p.setTextSize(50);
        cv.drawText("전장설계팀 · 차장", 94, 398, p);
        cv.drawText("Mobile  010-0000-0042", 94, 595, p);
        cv.drawText("card@example.test", 94, 702, p);
        try (FileOutputStream f = new FileOutputStream(output)) {
            assertTrue(b.compress(Bitmap.CompressFormat.JPEG, 94, f));
        } finally {
            b.recycle();
        }
        return output;
    }

    @Test
    public void atomicFieldsAndPhotoSurviveReopenAndNamesStayDistinct() throws Exception {
        File directory = new File(app.getCacheDir(), "card-store-test-" + UUID.randomUUID());
        assertTrue(directory.mkdir());
        Context isolated =
                new ContextWrapper(app) {
                    @Override
                    public File getNoBackupFilesDir() {
                        return directory;
                    }
                };
        String id;
        try (CardBook store = new CardBook(isolated)) {
            CardContact c = CardContact.suggest("박가람\n가상전장 주식회사\ncard@example.test");
            store.save(c, new byte[] {1, 2, 3});
            id = c.id;
            CardContact second = CardContact.suggest("박가람\n다른회사 주식회사");
            store.save(second, null);
            CardContact stale = store.get(id);
            c.note = "승인 도면 연락처";
            store.save(c, null);
            try {
                store.save(stale, null);
                fail("stale card");
            } catch (IllegalStateException expected) {
            }
        }
        try (CardBook again = new CardBook(isolated)) {
            assertEquals(2, again.list().size());
            assertArrayEquals(new byte[] {1, 2, 3}, again.photo(id));
            CardContact saved = again.get(id);
            assertEquals("승인 도면 연락처", saved.note);
            assertTrue(again.remove(saved));
            assertEquals(1, again.list().size());
        } finally {
            File[] files = directory.listFiles();
            if (files != null) for (File f : files) f.delete();
            directory.delete();
        }
    }

    private static View node(View parent, String label, Class<? extends View> type) {
        if (parent.getVisibility() != View.VISIBLE) return null;
        if (type.isInstance(parent)
                && label.contentEquals(
                        parent.getContentDescription() == null
                                ? ""
                                : parent.getContentDescription())) return parent;
        if (type.isInstance(parent)
                && parent instanceof TextView
                && label.contentEquals(((TextView) parent).getText())) return parent;
        if (parent instanceof ViewGroup) {
            ViewGroup group = (ViewGroup) parent;
            for (int i = 0; i < group.getChildCount(); i++) {
                View v = node(group.getChildAt(i), label, type);
                if (v != null) return v;
            }
        }
        return null;
    }

    private View find(Activity a, String label) {
        return find(a, label, View.class);
    }

    private <T extends View> T find(Activity a, String label, Class<T> type) {
        AtomicReference<View> out = new AtomicReference<>();
        inst.runOnMainSync(() -> out.set(node(a.getWindow().getDecorView(), label, type)));
        return type.cast(out.get());
    }

    private void click(Activity a, String label) {
        View found = find(a, label);
        assertNotNull(label, found);
        inst.runOnMainSync(found::performClick);
        inst.waitForIdleSync();
    }

    private void waitFor(BooleanSupplier test, int seconds, String reason) throws Exception {
        long end = android.os.SystemClock.elapsedRealtime() + seconds * 1000L;
        while (!test.getAsBoolean() && android.os.SystemClock.elapsedRealtime() < end)
            Thread.sleep(100);
        assertTrue(reason, test.getAsBoolean());
    }

    @Test
    public void realOfflineOcrUsesThePickedPhotoAndSavesManualCorrections() throws Exception {
        File file = photo();
        String unique = "회신담당 " + UUID.randomUUID().toString().substring(0, 8);
        Uri uri = FileProvider.getUriForFile(app, app.getPackageName() + ".cardphotos", file);
        Activity activity =
                inst.startActivitySync(
                        new Intent(app, CardBookActivity.class)
                                .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK));
        IntentFilter photoFilter = new IntentFilter(Intent.ACTION_OPEN_DOCUMENT);
        photoFilter.addCategory(Intent.CATEGORY_OPENABLE);
        photoFilter.addDataType("image/*");
        Instrumentation.ActivityMonitor picker =
                inst.addMonitor(
                        photoFilter,
                        new Instrumentation.ActivityResult(
                                Activity.RESULT_OK, new Intent().setData(uri)),
                        true);
        try {
            click(activity, "명함 추가");
            click(activity, "사진 선택");
            waitFor(
                    () -> find(activity, "인식한 내용을 확인하고 저장하세요.") != null,
                    65,
                    "Korean OCR did not finish in the real editor");
            assertTrue(picker.getHits() > 0);
            EditText email = find(activity, "이메일", EditText.class);
            assertEquals(
                    "card@example.test",
                    email.getText().toString().toLowerCase(java.util.Locale.ROOT));
            EditText name = find(activity, "이름", EditText.class);
            assertTrue(name.getText().toString().contains("박"));
            inst.runOnMainSync(() -> name.setText(unique));
            click(activity, "저장");
            assertNotNull(find(activity, unique));
            assertNotNull(find(activity, "명함 사진"));
            click(activity, "뒤로");
            EditText search = find(activity, "명함 검색", EditText.class);
            inst.runOnMainSync(() -> search.setText(unique));
            waitFor(() -> find(activity, unique) != null, 5, "saved contact not found");
            try (CardBook db = new CardBook(app)) {
                CardContact c = null;
                for (CardContact row : db.list()) if (unique.equals(row.name)) c = db.get(row.id);
                assertNotNull(c);
                assertTrue(c.hasPhoto);
                assertTrue(c.recognized.contains("가상"));
                assertTrue(db.photo(c.id).length > 1000);
            }
        } finally {
            inst.removeMonitor(picker);
            inst.runOnMainSync(activity::finish);
            file.delete();
            try (CardBook db = new CardBook(app)) {
                for (CardContact x : db.list()) if (unique.equals(x.name)) db.remove(x);
            }
        }
    }
}
