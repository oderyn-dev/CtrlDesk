package dev.oderyn.ctrldesk;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.ActivityNotFoundException;
import android.content.ClipData;
import android.content.Intent;
import android.content.res.ColorStateList;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.Bundle;
import android.provider.MediaStore;
import android.text.Editable;
import android.text.InputFilter;
import android.text.InputType;
import android.text.TextWatcher;
import android.view.Gravity;
import android.view.View;
import android.view.ViewGroup;
import android.view.WindowManager;
import android.widget.*;

import androidx.core.content.FileProvider;

import java.io.File;
import java.io.IOException;
import java.nio.file.Files;
import java.util.ArrayList;
import java.util.List;
import java.util.UUID;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class CardBookActivity extends Activity {
    private static final int INK = 0xff202825,
            MUTED = 0xff59665f,
            TEAL = 0xff116456,
            PAPER = 0xfffaf9f6,
            LINE = 0xffd5dcd6;
    private static final int CAMERA = 51, PICK = 52;

    private enum Screen {
        LIST,
        DETAIL,
        EDIT
    }

    private Screen page = Screen.LIST;
    private CardBook book;
    private LinearLayout root, content;
    private TextView status, rawText;
    private ImageView preview;
    private Button save, skip;
    private Uri pendingInput;
    private File pendingCamera;
    private EditText name, company, role, phone, email, note;
    private String query = "";
    private CardContact card;
    private File staged, camera;
    private boolean dirty, preparing, recognizing;
    private int ticket;
    private final ExecutorService worker = Executors.newSingleThreadExecutor();

    @Override
    protected void onCreate(Bundle state) {
        super.onCreate(state);
        book = new CardBook(getApplicationContext());
        pruneOldDraftPhotos();
        getWindow()
                .setSoftInputMode(
                        WindowManager.LayoutParams.SOFT_INPUT_ADJUST_RESIZE
                                | WindowManager.LayoutParams.SOFT_INPUT_STATE_ALWAYS_HIDDEN);
        getWindow()
                .getDecorView()
                .setSystemUiVisibility(
                        View.SYSTEM_UI_FLAG_LIGHT_STATUS_BAR
                                | View.SYSTEM_UI_FLAG_LIGHT_NAVIGATION_BAR);
        if (state != null) {
            query = state.getString("query", "");
            page = Screen.valueOf(state.getString("screen", "LIST"));
            String id = state.getString("id");
            if (id != null) card = book.get(id);
            if (page == Screen.EDIT && (card != null || state.getLong("rev") == 0)) {
                if (card == null) card = new CardContact();
                card.id = id;
                card.revision = state.getLong("rev");
                card.name = state.getString("name", "");
                card.company = state.getString("company", "");
                card.role = state.getString("role", "");
                card.phone = state.getString("phone", "");
                card.email = state.getString("email", "");
                card.note = state.getString("note", "");
                card.recognized = state.getString("ocr", "");
                staged = restoreFile(state.getString("staged"));
                camera = restoreFile(state.getString("camera"));
                dirty = state.getBoolean("dirty");
                String input = state.getString("pendingInput");
                if (input != null) pendingInput = Uri.parse(input);
                pendingCamera = restoreFile(state.getString("pendingCamera"));
            } else if (card == null) page = Screen.LIST;
        }
        render();
        if (page == Screen.EDIT && pendingInput != null) beginImage(pendingInput, pendingCamera);
        else if (page == Screen.EDIT && staged != null && card.recognized.isEmpty())
            runOcr(staged, ++ticket);
    }

    @Override
    protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putString("screen", page.name());
        out.putString("query", query);
        if (card == null) return;
        out.putString("id", card.id);
        out.putLong("rev", card.revision);
        if (page == Screen.EDIT) {
            pull();
            out.putString("name", card.name);
            out.putString("company", card.company);
            out.putString("role", card.role);
            out.putString("phone", card.phone);
            out.putString("email", card.email);
            out.putString("note", card.note);
            out.putString("ocr", card.recognized);
            out.putBoolean("dirty", dirty);
            if (staged != null) out.putString("staged", staged.getName());
            if (camera != null) out.putString("camera", camera.getName());
            if (pendingInput != null) out.putString("pendingInput", pendingInput.toString());
            if (pendingCamera != null) out.putString("pendingCamera", pendingCamera.getName());
        }
    }

    @Override
    protected void onDestroy() {
        ticket++;
        worker.shutdown();
        book.close();
        if (isFinishing()) discardFiles();
        super.onDestroy();
    }

    private File directory() {
        return new File(getCacheDir(), "card-capture");
    }

    private File temp() throws IOException {
        File dir = directory();
        if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("사진 저장 공간을 확인하세요.");
        File target = new File(dir, "card-" + UUID.randomUUID() + ".jpg");
        if (!target.createNewFile()) throw new IOException("사진 저장 공간을 확인하세요.");
        return target;
    }

    private File restoreFile(String n) {
        if (n == null || !n.matches("card-[a-f0-9-]{36}\\.jpg")) return null;
        File f = new File(directory(), n);
        return f.isFile() ? f : null;
    }

    private void pruneOldDraftPhotos() {
        File[] drafts = directory().listFiles();
        if (drafts == null) return;
        long cut = System.currentTimeMillis() - 48L * 60 * 60 * 1000;
        for (File f : drafts)
            if (f.isFile()
                    && f.getName().matches("card-[a-f0-9-]{36}\\.jpg")
                    && f.lastModified() < cut) erase(f);
    }

    private static void erase(File f) {
        if (f != null) f.delete();
    }

    private void discardFiles() {
        erase(staged);
        erase(camera);
        erase(pendingCamera);
        staged = null;
        camera = null;
        pendingInput = null;
        pendingCamera = null;
    }

    private boolean current(int id) {
        return id == ticket && !isFinishing() && !isDestroyed() && page == Screen.EDIT;
    }

    private int dp(int n) {
        return Math.round(n * getResources().getDisplayMetrics().density);
    }

    private TextView text(String value, int size, int color, boolean strong) {
        TextView v = new TextView(this);
        v.setText(value);
        v.setTextColor(color);
        v.setTextSize(size);
        if (strong) v.setTypeface(Typeface.create("sans-serif-medium", Typeface.NORMAL));
        return v;
    }

    private Button button(String title, boolean filled, Runnable click) {
        Button b = new Button(this, null, android.R.attr.borderlessButtonStyle);
        b.setAllCaps(false);
        b.setText(title);
        b.setTextSize(15);
        b.setTextColor(filled ? 0xffffffff : TEAL);
        b.setMinHeight(dp(48));
        if (filled) {
            GradientDrawable bg = new GradientDrawable();
            bg.setColor(TEAL);
            bg.setCornerRadius(dp(9));
            b.setBackground(bg);
        }
        b.setPadding(dp(11), 0, dp(11), 0);
        b.setOnClickListener(v -> click.run());
        return b;
    }

    private void render() {
        root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(PAPER);
        root.setFitsSystemWindows(true);
        root.setPadding(dp(16), dp(6), dp(16), dp(8));
        root.setFocusableInTouchMode(true);
        setContentView(root);
        LinearLayout header = new LinearLayout(this);
        header.setGravity(Gravity.CENTER_VERTICAL);
        root.addView(header);
        Button back = button("‹", false, this::back);
        back.setTextSize(30);
        back.setMinWidth(dp(44));
        back.setContentDescription("뒤로");
        header.addView(back);
        TextView title =
                text(
                        page == Screen.LIST
                                ? "명함첩"
                                : page == Screen.EDIT
                                        ? (card.revision == 0 ? "새 명함" : "명함 편집")
                                        : "명함",
                        22,
                        INK,
                        true);
        header.addView(title, new LinearLayout.LayoutParams(0, dp(55), 1));
        title.setGravity(Gravity.CENTER_VERTICAL);
        if (page == Screen.LIST)
            header.addView(
                    button(
                            "명함 추가",
                            true,
                            () -> {
                                card = new CardContact();
                                dirty = false;
                                page = Screen.EDIT;
                                render();
                            }));
        else if (page == Screen.DETAIL)
            header.addView(
                    button(
                            "편집",
                            false,
                            () -> {
                                dirty = false;
                                page = Screen.EDIT;
                                render();
                            }));
        else {
            save = button("저장", true, this::commit);
            header.addView(save);
        }
        if (page == Screen.LIST) {
            showList();
            return;
        }
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(false);
        root.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        content = new LinearLayout(this);
        content.setOrientation(LinearLayout.VERTICAL);
        content.setPadding(0, dp(10), 0, dp(20));
        scroll.addView(content);
        if (page == Screen.DETAIL) showDetail();
        else showEditor();
    }

    private abstract static class Watch implements TextWatcher {
        @Override
        public void beforeTextChanged(CharSequence s, int start, int count, int after) {}

        @Override
        public void onTextChanged(CharSequence s, int start, int before, int count) {}
    }

    private void showList() {
        EditText search = new EditText(this);
        search.setSingleLine();
        search.setHint("이름, 회사 또는 전화번호");
        search.setContentDescription("명함 검색");
        search.setText(query);
        search.setInputType(InputType.TYPE_CLASS_TEXT);
        root.addView(search);
        List<CardContact> all = book.list();
        ListView list = new ListView(this);
        list.setDividerHeight(dp(1));
        root.addView(list, new LinearLayout.LayoutParams(-1, 0, 1));
        TextView empty = text("", 15, MUTED, false);
        empty.setGravity(Gravity.CENTER);
        root.addView(empty, new LinearLayout.LayoutParams(-1, 0, 1));
        list.setEmptyView(empty);
        List<CardContact> visible = new ArrayList<>();
        BaseAdapter rows =
                new BaseAdapter() {
                    public int getCount() {
                        return visible.size();
                    }

                    public Object getItem(int i) {
                        return visible.get(i);
                    }

                    public long getItemId(int i) {
                        return i;
                    }

                    public View getView(int i, View old, ViewGroup parent) {
                        LinearLayout row = (LinearLayout) old;
                        if (row == null) {
                            row = new LinearLayout(CardBookActivity.this);
                            row.setOrientation(LinearLayout.VERTICAL);
                            row.setPadding(dp(4), dp(12), dp(4), dp(12));
                            row.addView(text("", 17, INK, true));
                            row.addView(text("", 14, MUTED, false));
                        }
                        CardContact c = visible.get(i);
                        ((TextView) row.getChildAt(0)).setText(c.displayName());
                        TextView sub = (TextView) row.getChildAt(1);
                        String detail = join(c.name.isEmpty() ? "" : c.company, c.role);
                        if (detail.isEmpty()) detail = c.phone.isEmpty() ? c.email : c.phone;
                        sub.setText(detail);
                        sub.setVisibility(detail.isEmpty() ? View.GONE : View.VISIBLE);
                        return row;
                    }
                };
        list.setAdapter(rows);
        Runnable filter =
                () -> {
                    visible.clear();
                    for (CardContact c : all) if (c.matches(query)) visible.add(c);
                    empty.setText(query.trim().isEmpty() ? "저장한 명함이 없습니다." : "검색 결과가 없습니다.");
                    rows.notifyDataSetChanged();
                };
        search.addTextChangedListener(
                new Watch() {
                    public void afterTextChanged(Editable e) {
                        query = e.toString();
                        filter.run();
                    }
                });
        filter.run();
        list.setOnItemClickListener(
                (p, v, i, id) -> {
                    card = book.get(visible.get(i).id);
                    if (card != null) {
                        page = Screen.DETAIL;
                        render();
                    }
                });
    }

    private static String join(String a, String b) {
        return a.isEmpty() ? b : b.isEmpty() ? a : a + " · " + b;
    }

    private void hint(String message) {
        Toast.makeText(this, message, Toast.LENGTH_LONG).show();
    }

    private void line(String value, int size, boolean prominent) {
        if (value.isEmpty()) return;
        TextView t = text(value, size, prominent ? INK : MUTED, prominent);
        t.setTextIsSelectable(true);
        t.setPadding(dp(2), dp(4), dp(2), dp(4));
        content.addView(t);
    }

    private void showDetail() {
        image();
        line(card.displayName(), 24, true);
        line(join(card.name.isEmpty() ? "" : card.company, card.role), 16, false);
        if (!card.phone.isEmpty())
            content.addView(
                    button(
                            card.phone,
                            false,
                            () ->
                                    open(
                                            new Intent(
                                                    Intent.ACTION_DIAL,
                                                    Uri.fromParts("tel", card.phone, null)))));
        if (!card.email.isEmpty())
            content.addView(
                    button(
                            card.email,
                            false,
                            () ->
                                    open(
                                            new Intent(
                                                    Intent.ACTION_SENDTO,
                                                    Uri.fromParts("mailto", card.email, null)))));
        line(card.note, 16, false);
        Button remove =
                button(
                        "명함 삭제",
                        false,
                        () ->
                                new AlertDialog.Builder(this)
                                        .setTitle("이 명함을 삭제할까요?")
                                        .setMessage(card.displayName())
                                        .setNegativeButton("취소", null)
                                        .setPositiveButton(
                                                "삭제",
                                                (d, v) -> {
                                                    try {
                                                        if (!book.remove(card)) hint("명함이 변경됐습니다.");
                                                        card = null;
                                                        page = Screen.LIST;
                                                        render();
                                                    } catch (RuntimeException ex) {
                                                        hint("명함을 삭제할 수 없습니다.");
                                                    }
                                                })
                                        .show());
        remove.setTextColor(0xff94423b);
        content.addView(remove);
    }

    private void open(Intent action) {
        try {
            startActivity(action);
        } catch (ActivityNotFoundException e) {
            hint("이 작업을 열 수 있는 앱이 없습니다.");
        }
    }

    private void image() {
        preview = new ImageView(this);
        preview.setContentDescription("명함 사진");
        preview.setScaleType(ImageView.ScaleType.FIT_CENTER);
        content.addView(preview, new LinearLayout.LayoutParams(-1, dp(150)));
        setPhoto();
        preview.setOnClickListener(
                v -> {
                    Bitmap b = bitmap(1);
                    if (b == null) return;
                    ImageView large = new ImageView(this);
                    large.setImageBitmap(b);
                    large.setAdjustViewBounds(true);
                    new AlertDialog.Builder(this)
                            .setView(large)
                            .setPositiveButton("닫기", null)
                            .show();
                });
    }

    private Bitmap bitmap(int sample) {
        BitmapFactory.Options o = new BitmapFactory.Options();
        o.inSampleSize = sample;
        if (staged != null) return BitmapFactory.decodeFile(staged.getPath(), o);
        if (card == null || !card.hasPhoto) return null;
        byte[] bytes = book.photo(card.id);
        return bytes == null ? null : BitmapFactory.decodeByteArray(bytes, 0, bytes.length, o);
    }

    private void setPhoto() {
        Bitmap b = bitmap(2);
        preview.setImageBitmap(b);
        preview.setVisibility(b == null ? View.GONE : View.VISIBLE);
    }

    private void showEditor() {
        image();
        LinearLayout actions = new LinearLayout(this);
        content.addView(actions);
        actions.addView(button("촬영", false, this::capture));
        actions.addView(button("사진 선택", false, this::pick));
        status = text("", 13, MUTED, false);
        content.addView(status);
        skip =
                button(
                        "직접 입력",
                        false,
                        () -> {
                            ticket++;
                            finishOcr("사진을 보며 직접 입력하세요.");
                        });
        skip.setVisibility(View.GONE);
        content.addView(skip);
        name =
                field(
                        "이름",
                        card.name,
                        InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PERSON_NAME,
                        100);
        company = field("회사", card.company, InputType.TYPE_CLASS_TEXT, 160);
        role = field("부서·직책", card.role, InputType.TYPE_CLASS_TEXT, 160);
        phone = field("전화번호", card.phone, InputType.TYPE_CLASS_PHONE, 65);
        email =
                field(
                        "이메일",
                        card.email,
                        InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS,
                        180);
        note =
                field(
                        "메모",
                        card.note,
                        InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_FLAG_MULTI_LINE,
                        2000);
        rawText = text("", 14, MUTED, false);
        rawText.setTextIsSelectable(true);
        content.addView(rawText);
        Button raw =
                button(
                        "인식한 글 보기",
                        false,
                        () -> {
                            rawText.setText(
                                    card.recognized.isEmpty() ? "인식한 글이 없습니다." : card.recognized);
                            rawText.setVisibility(
                                    rawText.getVisibility() == View.VISIBLE
                                            ? View.GONE
                                            : View.VISIBLE);
                        });
        content.addView(raw);
        rawText.setVisibility(View.GONE);
        save.setEnabled(!preparing);
    }

    private EditText field(String label, String value, int type, int limit) {
        TextView l = text(label, 13, MUTED, true);
        l.setPadding(dp(2), dp(8), 0, 0);
        content.addView(l);
        EditText ed = new EditText(this);
        ed.setId(View.generateViewId());
        ed.setSaveEnabled(false);
        l.setLabelFor(ed.getId());
        ed.setContentDescription(label);
        ed.setTextSize(16);
        ed.setSingleLine((type & InputType.TYPE_TEXT_FLAG_MULTI_LINE) == 0);
        ed.setInputType(type);
        ed.setFilters(new InputFilter[] {new InputFilter.LengthFilter(limit)});
        ed.setText(value);
        ed.setBackgroundTintList(ColorStateList.valueOf(LINE));
        ed.setMinHeight(dp(44));
        content.addView(ed);
        ed.addTextChangedListener(
                new Watch() {
                    public void afterTextChanged(Editable e) {
                        ed.setTag(Boolean.TRUE);
                        dirty = true;
                    }
                });
        return ed;
    }

    private void pull() {
        if (name == null) return;
        card.name = value(name);
        card.company = value(company);
        card.role = value(role);
        card.phone = value(phone);
        card.email = value(email);
        card.note = value(note);
    }

    private static String value(EditText field) {
        return field.getText().toString().trim();
    }

    private void pick() {
        Intent i =
                new Intent(Intent.ACTION_OPEN_DOCUMENT)
                        .addCategory(Intent.CATEGORY_OPENABLE)
                        .setType("image/*");
        try {
            startActivityForResult(i, PICK);
        } catch (ActivityNotFoundException e) {
            hint("사진 선택기를 열 수 없습니다.");
        }
    }

    private void capture() {
        try {
            erase(camera);
            camera = temp();
            Uri uri = FileProvider.getUriForFile(this, getPackageName() + ".cardphotos", camera);
            Intent i =
                    new Intent(MediaStore.ACTION_IMAGE_CAPTURE)
                            .putExtra(MediaStore.EXTRA_OUTPUT, uri)
                            .addFlags(
                                    Intent.FLAG_GRANT_READ_URI_PERMISSION
                                            | Intent.FLAG_GRANT_WRITE_URI_PERMISSION);
            i.setClipData(ClipData.newRawUri("명함 촬영", uri));
            startActivityForResult(i, CAMERA);
        } catch (IOException | RuntimeException e) {
            erase(camera);
            camera = null;
            hint("카메라를 열 수 없습니다. 사진을 선택하거나 직접 입력하세요.");
        }
    }

    @Override
    protected void onActivityResult(int request, int result, Intent data) {
        super.onActivityResult(request, result, data);
        if (request != PICK && request != CAMERA) return;
        if (result != RESULT_OK || page != Screen.EDIT) {
            if (request == CAMERA) {
                erase(camera);
                camera = null;
            }
            return;
        }
        File taken = request == CAMERA ? camera : null;
        if (request == CAMERA) camera = null;
        Uri uri = taken != null ? Uri.fromFile(taken) : data == null ? null : data.getData();
        if (uri == null) {
            hint("사진을 읽을 수 없습니다.");
            return;
        }
        beginImage(uri, taken);
    }

    private void beginImage(Uri uri, File taken) {
        pendingInput = uri;
        pendingCamera = taken;
        final int id = ++ticket;
        preparing = true;
        recognizing = false;
        skip.setVisibility(View.GONE);
        save.setEnabled(false);
        status.setText("사진을 읽는 중…");
        worker.execute(
                () -> {
                    File output = null;
                    try {
                        output = temp();
                        CardImages.prepare(getContentResolver(), uri, output);
                        File prepared = output;
                        runOnUiThread(
                                () -> {
                                    if (!current(id)) {
                                        erase(prepared);
                                        if (!isChangingConfigurations()) erase(taken);
                                        return;
                                    }
                                    pendingInput = null;
                                    pendingCamera = null;
                                    erase(taken);
                                    erase(staged);
                                    staged = prepared;
                                    dirty = true;
                                    card.recognized = "";
                                    rawText.setVisibility(View.GONE);
                                    preparing = false;
                                    save.setEnabled(true);
                                    setPhoto();
                                    runOcr(staged, id);
                                });
                    } catch (Exception e) {
                        erase(output);
                        runOnUiThread(
                                () -> {
                                    if (current(id)) {
                                        pendingInput = null;
                                        pendingCamera = null;
                                        erase(taken);
                                        preparing = false;
                                        save.setEnabled(true);
                                        status.setText("사진을 읽지 못했습니다. 다른 사진을 선택하거나 직접 입력하세요.");
                                    } else if (!isChangingConfigurations()) erase(taken);
                                });
                    }
                });
    }

    private void runOcr(File source, int id) {
        recognizing = true;
        save.setEnabled(false);
        skip.setVisibility(View.VISIBLE);
        status.setText("명함에서 글자를 읽고 있습니다…");
        worker.execute(
                () -> {
                    try {
                        CardContact result = CardContact.suggest(CardImages.recognize(source));
                        runOnUiThread(
                                () -> {
                                    if (current(id)) {
                                        card.recognized = result.recognized;
                                        suggest(name, result.name);
                                        suggest(company, result.company);
                                        suggest(role, result.role);
                                        suggest(phone, result.phone);
                                        suggest(email, result.email);
                                        finishOcr(
                                                result.recognized.trim().isEmpty()
                                                        ? "읽힌 글자가 없습니다. 사진을 보며 입력하세요."
                                                        : "인식한 내용을 확인하고 저장하세요.");
                                    }
                                });
                    } catch (Exception e) {
                        runOnUiThread(
                                () -> {
                                    if (current(id)) finishOcr("글자를 읽지 못했습니다. 사진을 보며 입력할 수 있습니다.");
                                });
                    }
                });
    }

    private void finishOcr(String result) {
        recognizing = false;
        save.setEnabled(!preparing);
        skip.setVisibility(View.GONE);
        status.setText(result);
    }

    private static void suggest(EditText field, String suggestion) {
        if (field.length() == 0 && !Boolean.TRUE.equals(field.getTag()) && !suggestion.isEmpty())
            field.setText(suggestion);
    }

    private void commit() {
        if (preparing || recognizing) return;
        pull();
        if (staged == null
                && !card.hasPhoto
                && card.name.isEmpty()
                && card.company.isEmpty()
                && card.phone.isEmpty()
                && card.email.isEmpty()) {
            name.setError("이름, 회사, 연락처 또는 사진을 하나 이상 넣으세요.");
            name.requestFocus();
            return;
        }
        try {
            byte[] replacement = staged == null ? null : Files.readAllBytes(staged.toPath());
            book.save(card, replacement);
            ticket++;
            dirty = false;
            discardFiles();
            page = Screen.DETAIL;
            render();
        } catch (Exception e) {
            status.setText(
                    e instanceof IllegalStateException
                            ? e.getMessage()
                            : "저장할 수 없습니다. 입력을 확인하고 다시 시도하세요.");
        }
    }

    @Override
    public void onBackPressed() {
        back();
    }

    private void back() {
        if (page == Screen.LIST) {
            finish();
            return;
        }
        if (page == Screen.DETAIL) {
            card = null;
            page = Screen.LIST;
            render();
            return;
        }
        if (dirty)
            new AlertDialog.Builder(this)
                    .setTitle("수정 중인 명함을 닫을까요?")
                    .setNegativeButton("계속 편집", null)
                    .setPositiveButton("변경 버리기", (d, v) -> leaveEditor())
                    .show();
        else leaveEditor();
    }

    private void leaveEditor() {
        ticket++;
        preparing = false;
        recognizing = false;
        discardFiles();
        card = card.revision == 0 ? null : book.get(card.id);
        page = card == null ? Screen.LIST : Screen.DETAIL;
        render();
    }
}
