package dev.oderyn.ctrldesk;

import org.json.JSONObject;

import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.RandomAccessFile;
import java.nio.ByteBuffer;
import java.nio.ByteOrder;
import java.nio.channels.FileLock;
import java.nio.channels.OverlappingFileLockException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Comparator;
import java.util.Locale;
import java.util.UUID;

final class MeetingFiles {
    static final int RATE = 16000;
    private static final int HEADER = 44;
    private static final long MAX_DATA = 0xffffffffL - 36;
    private final File dir;
    private static final Object CLIPS = new Object();

    MeetingFiles(File root, String pc, String id) throws Exception {
        byte[] bytes =
                MessageDigest.getInstance("SHA-256")
                        .digest((pc + "\0" + id).getBytes(StandardCharsets.UTF_8));
        StringBuilder key = new StringBuilder();
        for (byte b : bytes) key.append(String.format(Locale.ROOT, "%02x", b & 255));
        dir = new File(new File(root, "meetings-v1"), key.toString());
        if (!dir.isDirectory() && !dir.mkdirs()) throw new IOException("Meeting directory");
        recover();
    }

    static final class Notes {
        String transcript = "", discussion = "", decisions = "", actions = "", memo = "";
        boolean discussionEdited;
    }

    Notes read() throws Exception {
        Notes n = new Notes();
        File file = new File(dir, "notes.json");
        if (!file.isFile()) return n;
        JSONObject json =
                new JSONObject(
                        new String(Files.readAllBytes(file.toPath()), StandardCharsets.UTF_8));
        n.transcript = json.getString("transcript");
        n.discussion =
                json.has("discussion")
                        ? json.getString("discussion")
                        : MeetingHighlights.extract(n.transcript);
        n.discussionEdited = json.optBoolean("discussionEdited", false);
        n.decisions = json.getString("decisions");
        n.actions = json.getString("actions");
        n.memo = json.getString("memo");
        return n;
    }

    void save(Notes n) throws Exception {
        JSONObject json =
                new JSONObject()
                        .put("transcript", n.transcript)
                        .put("discussion", n.discussion)
                        .put("discussionEdited", n.discussionEdited)
                        .put("decisions", n.decisions)
                        .put("actions", n.actions)
                        .put("memo", n.memo);
        File file = File.createTempFile("notes-", ".tmp", dir);
        try {
            try (FileOutputStream out = new FileOutputStream(file)) {
                out.write(json.toString().getBytes(StandardCharsets.UTF_8));
                out.getFD().sync();
            }
            Files.move(
                    file.toPath(),
                    new File(dir, "notes.json").toPath(),
                    StandardCopyOption.REPLACE_EXISTING,
                    StandardCopyOption.ATOMIC_MOVE);
        } finally {
            if (file.exists()) file.delete();
        }
    }

    static String append(String original, String text) {
        return original.isEmpty() ? text : original + "\n" + text;
    }

    // Keep the speaker's words. A question, suggestion or unfinished partial is not an agreement.
    static void classify(Notes n, String utterance) {
        for (String sentence : utterance.split("(?<=[.!?。！？])\\s+|\\n")) {
            String s = sentence.trim();
            if (s.isEmpty()
                    || s.endsWith("?")
                    || s.endsWith("？")
                    || s.matches(".*(할까요|될까요|했나요|합니까|하나요|인지|좋겠습니다|모르겠습니다)[.!]?$")) continue;
            if (decision(s)) n.decisions = addOnce(n.decisions, s);
            if (action(s)) n.actions = addOnce(n.actions, s);
        }
    }

    private static final java.util.regex.Pattern DECISION =
            java.util.regex.Pattern.compile(
                    ".*(하기로 (했습니다|했어요|합의했습니다)|확정(했습니다|되었습니다|됐습니다)|승인(했습니다|됐습니다)|결정했습니다)[.!]?$");
    private static final java.util.regex.Pattern ACTION =
            java.util.regex.Pattern.compile(
                    ".*((전달|검토|공유|수정|회신|준비|확인|제출|작성|정리|발송|연락|보고|담당)(하겠습니다|할게요|하기로"
                        + " 했습니다)|보내겠습니다|맡겠습니다|보낼게요|맡을게요)[.!]?$");

    static boolean decision(String s) {
        return DECISION.matcher(s).matches();
    }

    static boolean action(String s) {
        return ACTION.matcher(s).matches();
    }

    private static String addOnce(String section, String text) {
        return Arrays.asList(section.split("\n")).contains(text) ? section : append(section, text);
    }

    File[] clips() {
        File[] all = dir.listFiles((d, n) -> n.endsWith(".wav"));
        if (all == null) return new File[0];
        Arrays.sort(all, Comparator.comparing(File::getName).reversed());
        return all;
    }

    Recording newRecording() throws IOException {
        synchronized (CLIPS) {
            return new Recording(
                    new File(dir, System.currentTimeMillis() + "-" + UUID.randomUUID() + ".part"));
        }
    }

    boolean delete(File clip) {
        return dir.equals(clip.getParentFile()) && clip.getName().endsWith(".wav") && clip.delete();
    }

    private void recover() throws IOException {
        File[] partials = dir.listFiles((d, n) -> n.endsWith(".part"));
        if (partials == null) return;
        synchronized (CLIPS) {
            for (File f : partials) {
                if (!f.isFile()) continue;
                boolean usable;
                try (RandomAccessFile audio = new RandomAccessFile(f, "rw");
                        FileLock lock = audio.getChannel().tryLock()) {
                    if (lock == null) continue;
                    usable = finishHeader(audio);
                } catch (OverlappingFileLockException stillRecording) {
                    continue;
                }
                publish(f, usable);
            }
        }
    }

    private static boolean finishHeader(RandomAccessFile audio) throws IOException {
        long bytes = Math.max(0, audio.length() - HEADER) & ~1L;
        if (bytes == 0) return false;
        audio.setLength(HEADER + bytes);
        header(audio, bytes);
        audio.getFD().sync();
        return true;
    }

    private static void publish(File part, boolean usable) throws IOException {
        if (!usable) {
            Files.deleteIfExists(part.toPath());
            return;
        }
        File clip = new File(part.getParentFile(), part.getName().replace(".part", ".wav"));
        Files.move(part.toPath(), clip.toPath(), StandardCopyOption.ATOMIC_MOVE);
    }

    private static void header(RandomAccessFile f, long n) throws IOException {
        ByteBuffer h = ByteBuffer.allocate(HEADER).order(ByteOrder.LITTLE_ENDIAN);
        h.putInt(0x46464952).putInt((int) (n + 36)).putInt(0x45564157).putInt(0x20746d66);
        h.putInt(16).putShort((short) 1).putShort((short) 1).putInt(RATE).putInt(RATE * 2);
        h.putShort((short) 2).putShort((short) 16).putInt(0x61746164).putInt((int) n);
        f.seek(0);
        f.write(h.array());
    }

    static final class Recording implements AutoCloseable {
        private final File part;
        private final RandomAccessFile audio;
        private final FileLock lock;
        private long bytes, synced;
        private boolean closed;

        Recording(File file) throws IOException {
            part = file;
            audio = new RandomAccessFile(file, "rw");
            try {
                lock = audio.getChannel().lock();
                header(audio, 0);
            } catch (IOException | RuntimeException problem) {
                audio.close();
                throw problem;
            }
        }

        void write(byte[] buffer, int size) throws IOException {
            if (closed || size < 0 || (size & 1) != 0 || bytes + size > MAX_DATA)
                throw new IOException("Audio capacity");
            audio.write(buffer, 0, size);
            bytes += size;
            if (bytes - synced >= RATE * 2L * 5) {
                audio.getFD().sync();
                synced = bytes;
            }
        }

        boolean hasSamples() {
            return bytes > 0;
        }

        @Override
        public void close() throws IOException {
            if (closed) return;
            closed = true;
            synchronized (CLIPS) {
                boolean usable;
                try {
                    usable = finishHeader(audio);
                } finally {
                    try {
                        lock.release();
                    } finally {
                        audio.close();
                    }
                }
                publish(part, usable);
            }
        }
    }
}
