package dev.oderyn.ctrldesk;

import android.Manifest;
import android.content.Context;
import android.content.pm.PackageManager;
import android.media.AudioAttributes;
import android.media.AudioFocusRequest;
import android.media.AudioFormat;
import android.media.AudioManager;
import android.media.AudioRecord;
import android.media.AudioRecordingConfiguration;
import android.media.MediaRecorder;
import android.os.Build;
import android.os.Handler;
import android.os.Looper;
import android.os.Process;
import android.os.SystemClock;

import java.io.File;
import java.io.IOException;

final class MeetingCapture {
    interface Listener {
        void ended(String message);
    }

    private final Context context;
    private final MeetingFiles files;
    private final MeetingSpeech speech;
    private final Listener listener;
    private final Handler main = new Handler(Looper.getMainLooper());
    private final AudioManager manager;
    private final File volume;
    private AudioFocusRequest focus;
    private AudioRecord mic;
    private volatile boolean running;
    private volatile String endMessage = "녹음을 저장했어요.";

    MeetingCapture(Context c, MeetingFiles files, MeetingSpeech speech, Listener listener) {
        context = c.getApplicationContext();
        this.files = files;
        this.speech = speech;
        this.listener = listener;
        manager = context.getSystemService(AudioManager.class);
        volume = context.getNoBackupFilesDir();
    }

    void start() throws Exception {
        if (!canRecord()) throw new IOException("마이크 권한과 통화 상태를 확인하세요.");
        if (volume.getUsableSpace() < 2_000_000) throw new IOException("녹음을 시작할 저장 공간이 부족해요.");
        AudioAttributes attributes =
                new AudioAttributes.Builder()
                        .setUsage(AudioAttributes.USAGE_VOICE_COMMUNICATION)
                        .setContentType(AudioAttributes.CONTENT_TYPE_SPEECH)
                        .build();
        focus =
                new AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN_TRANSIENT)
                        .setAudioAttributes(attributes)
                        .setOnAudioFocusChangeListener(
                                change -> {
                                    if (change < 0) stop("다른 앱이 오디오를 사용해 녹음을 마쳤어요.");
                                },
                                main)
                        .build();
        if (manager.requestAudioFocus(focus) != AudioManager.AUDIOFOCUS_REQUEST_GRANTED)
            throw new IOException("다른 앱이 오디오를 사용하고 있어요.");
        MeetingFiles.Recording draft = null;
        try {
            int min =
                    AudioRecord.getMinBufferSize(
                            MeetingFiles.RATE,
                            AudioFormat.CHANNEL_IN_MONO,
                            AudioFormat.ENCODING_PCM_16BIT);
            if (min <= 0) throw new IOException("이 기기의 마이크 형식을 열 수 없어요.");
            AudioRecord.Builder builder =
                    new AudioRecord.Builder()
                            .setAudioSource(MediaRecorder.AudioSource.VOICE_RECOGNITION)
                            .setAudioFormat(
                                    new AudioFormat.Builder()
                                            .setSampleRate(MeetingFiles.RATE)
                                            .setChannelMask(AudioFormat.CHANNEL_IN_MONO)
                                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                                            .build())
                            .setBufferSizeInBytes(Math.max(min * 2, 8192));
            if (Build.VERSION.SDK_INT >= 30) builder.setPrivacySensitive(true);
            mic = builder.build();
            draft = files.newRecording();
            mic.startRecording();
            if (mic.getRecordingState() != AudioRecord.RECORDSTATE_RECORDING)
                throw new IOException("마이크를 시작할 수 없어요.");
            running = true;
            final MeetingFiles.Recording target = draft;
            new Thread(() -> record(target), "CtrlDesk meeting audio").start();
        } catch (Exception ex) {
            release();
            if (draft != null) draft.close();
            throw ex;
        }
    }

    private boolean canRecord() {
        int mode = manager.getMode();
        return context.checkSelfPermission(Manifest.permission.RECORD_AUDIO)
                        == PackageManager.PERMISSION_GRANTED
                && mode != AudioManager.MODE_RINGTONE
                && mode != AudioManager.MODE_IN_CALL
                && mode != AudioManager.MODE_IN_COMMUNICATION;
    }

    private void record(MeetingFiles.Recording target) {
        try {
            Process.setThreadPriority(Process.THREAD_PRIORITY_AUDIO);
            byte[] buffer = new byte[2048];
            long checked = 0;
            while (running) {
                long now = SystemClock.elapsedRealtime();
                if (now - checked >= 350) {
                    checked = now;
                    if (!canRecord()) {
                        endMessage = "통화 또는 마이크 권한 변경으로 녹음을 마쳤어요.";
                        break;
                    }
                    if (Build.VERSION.SDK_INT >= 29) {
                        AudioRecordingConfiguration state = mic.getActiveRecordingConfiguration();
                        if (state != null && state.isClientSilenced()) {
                            endMessage = "마이크 입력이 차단되어 녹음을 마쳤어요.";
                            break;
                        }
                    }
                    if (volume.getUsableSpace() < 1_000_000) {
                        endMessage = "저장 공간이 부족해 지금까지의 녹음을 저장했어요.";
                        break;
                    }
                }
                int n = mic.read(buffer, 0, buffer.length, AudioRecord.READ_NON_BLOCKING);
                if (!running) break;
                if (n < 0) throw new IOException("Microphone disconnected");
                if (n == 0) {
                    SystemClock.sleep(12);
                    continue;
                }
                target.write(buffer, n);
                if (speech != null) speech.write(buffer, n);
            }
        } catch (Exception error) {
            if (running) endMessage = "녹음이 중단됐어요. 저장된 부분을 확인하세요.";
        } finally {
            synchronized (this) {
                running = false;
                release();
            }
            try {
                target.close();
                if (!target.hasSamples()) endMessage = "저장할 음성 없이 녹음을 마쳤어요.";
            } catch (IOException failed) {
                endMessage = "녹음 파일을 마무리하지 못했어요. 공간을 확보한 뒤 다시 열어 주세요.";
            }
            main.post(() -> listener.ended(endMessage));
        }
    }

    synchronized void stop(String reason) {
        if (!running) return;
        if (reason != null) endMessage = reason;
        running = false;
        try {
            mic.stop();
        } catch (RuntimeException ignored) {
        }
    }

    private void release() {
        if (mic != null) {
            try {
                mic.release();
            } catch (RuntimeException ignored) {
            }
            mic = null;
        }
        if (focus != null) {
            manager.abandonAudioFocusRequest(focus);
            focus = null;
        }
    }
}
