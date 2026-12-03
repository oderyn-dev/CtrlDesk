package dev.oderyn.ctrldesk;

import android.content.Context;
import android.content.Intent;
import android.media.AudioFormat;
import android.os.Build;
import android.os.Bundle;
import android.os.Handler;
import android.os.Looper;
import android.os.ParcelFileDescriptor;
import android.speech.RecognitionListener;
import android.speech.RecognitionSupport;
import android.speech.RecognitionSupportCallback;
import android.speech.RecognizerIntent;
import android.speech.SpeechRecognizer;
import android.system.Os;
import android.system.OsConstants;

import java.io.Closeable;
import java.io.IOException;
import java.util.ArrayList;
import java.util.Locale;

@android.annotation.TargetApi(33)
final class MeetingSpeech implements RecognitionListener, AutoCloseable {
    interface Listener {
        void ready(boolean live);

        void text(String words, boolean confirmed);

        void unavailable();
    }

    private final Context context;
    private final Listener listener;
    private final Handler main = new Handler(Looper.getMainLooper());
    private SpeechRecognizer recognizer;
    private ParcelFileDescriptor input, output;
    private ParcelFileDescriptor.AutoCloseInputStream meter;
    private boolean closed, ready, receivedSegments, finishing;
    private final Runnable timeout = this::failed;

    MeetingSpeech(Context context, Listener listener) {
        this.context = context;
        this.listener = listener;
    }

    void start() {
        start(null);
    }

    void start(SpeechRecognizer supplied) {
        try {
            if (Build.VERSION.SDK_INT < 33
                    || supplied == null
                            && !SpeechRecognizer.isOnDeviceRecognitionAvailable(context)) {
                failed();
                return;
            }
            recognizer =
                    supplied != null
                            ? supplied
                            : SpeechRecognizer.createOnDeviceSpeechRecognizer(context);
            recognizer.setRecognitionListener(this);
            ParcelFileDescriptor[] pipe = ParcelFileDescriptor.createPipe();
            input = pipe[0];
            output = pipe[1];
            meter =
                    new ParcelFileDescriptor.AutoCloseInputStream(
                            ParcelFileDescriptor.dup(input.getFileDescriptor()));
            Os.fcntlInt(
                    output.getFileDescriptor(),
                    OsConstants.F_SETFL,
                    Os.fcntlInt(output.getFileDescriptor(), OsConstants.F_GETFL, 0)
                            | OsConstants.O_NONBLOCK);
            Intent intent =
                    new Intent(RecognizerIntent.ACTION_RECOGNIZE_SPEECH)
                            .putExtra(
                                    RecognizerIntent.EXTRA_LANGUAGE_MODEL,
                                    RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
                            .putExtra(RecognizerIntent.EXTRA_LANGUAGE, "ko-KR")
                            .putExtra(RecognizerIntent.EXTRA_PARTIAL_RESULTS, true)
                            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE, input)
                            .putExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE_CHANNEL_COUNT, 1)
                            .putExtra(
                                    RecognizerIntent.EXTRA_AUDIO_SOURCE_ENCODING,
                                    AudioFormat.ENCODING_PCM_16BIT)
                            .putExtra(
                                    RecognizerIntent.EXTRA_AUDIO_SOURCE_SAMPLING_RATE,
                                    MeetingFiles.RATE)
                            .putExtra(
                                    RecognizerIntent.EXTRA_SEGMENTED_SESSION,
                                    RecognizerIntent.EXTRA_AUDIO_SOURCE);
            main.postDelayed(timeout, 3800);
            recognizer.checkRecognitionSupport(
                    intent,
                    context.getMainExecutor(),
                    new RecognitionSupportCallback() {
                        @Override
                        public void onSupportResult(RecognitionSupport support) {
                            if (closed) return;
                            boolean korean = false;
                            for (String code : support.getInstalledOnDeviceLanguages())
                                if ("ko"
                                        .equals(
                                                Locale.forLanguageTag(code.replace('_', '-'))
                                                        .getLanguage())) korean = true;
                            if (!korean) {
                                failed();
                                return;
                            }
                            try {
                                // Some platform engines ignore EXTRA_AUDIO_SOURCE and open their
                                // own mic.
                                // Prove this engine consumes supplied PCM before opening our only
                                // AudioRecord.
                                byte[] silence = new byte[3200];
                                int bytes =
                                        Os.write(
                                                output.getFileDescriptor(),
                                                silence,
                                                0,
                                                silence.length);
                                if (bytes != silence.length || meter.available() != bytes) {
                                    failed();
                                    return;
                                }
                                recognizer.startListening(intent);
                                observeSource(bytes);
                            } catch (Exception badEngine) {
                                failed();
                            }
                        }

                        @Override
                        public void onError(int error) {
                            failed();
                        }
                    });
        } catch (Exception unavailable) {
            failed();
        }
    }

    private void observeSource(int bytes) {
        if (closed) return;
        try {
            if (meter.available() < bytes) {
                main.removeCallbacks(timeout);
                ready = true;
                listener.ready(true);
            } else main.postDelayed(() -> observeSource(bytes), 45);
        } catch (IOException unavailable) {
            failed();
        }
    }

    // Never let a stalled recognizer block the recording or disk flush.
    synchronized void write(byte[] data, int bytes) {
        if (output == null || !ready) return;
        try {
            if (Os.write(output.getFileDescriptor(), data, 0, bytes) == bytes) return;
        } catch (Exception unavailable) {
            /* Drop the transcript stream, preserve the WAV. */
        }
        closeQuietly(output);
        output = null;
        main.post(this::failed);
    }

    synchronized void finishInput() {
        finishing = true;
        closeQuietly(output);
        output = null;
        if (!closed) main.postDelayed(this::close, 2400);
    }

    private void failed() {
        if (closed) return;
        boolean started = ready;
        close();
        if (started) listener.unavailable();
        else listener.ready(false);
    }

    private static void closeQuietly(Closeable c) {
        if (c != null)
            try {
                c.close();
            } catch (IOException ignored) {
            }
    }

    @Override
    public synchronized void close() {
        if (closed) return;
        closed = true;
        main.removeCallbacksAndMessages(null);
        if (recognizer != null) {
            try {
                recognizer.cancel();
            } catch (RuntimeException ignored) {
            }
            try {
                recognizer.destroy();
            } catch (RuntimeException ignored) {
            }
        }
        closeQuietly(meter);
        closeQuietly(input);
        closeQuietly(output);
        meter = null;
        input = null;
        output = null;
    }

    private void deliver(Bundle result, boolean confirmed) {
        if (closed || !ready || result == null) return;
        ArrayList<String> strings = result.getStringArrayList(SpeechRecognizer.RESULTS_RECOGNITION);
        if (strings != null && !strings.isEmpty()) {
            String words = strings.get(0).trim();
            if (!words.isEmpty()) listener.text(words, confirmed);
        }
    }

    @Override
    public void onSegmentResults(Bundle result) {
        if (!closed && ready) {
            receivedSegments = true;
            deliver(result, true);
        }
    }

    @Override
    public void onPartialResults(Bundle result) {
        deliver(result, false);
    }

    @Override
    public void onResults(Bundle result) {
        if (!receivedSegments) deliver(result, true);
        if (finishing) close();
        else failed();
    }

    @Override
    public void onEndOfSegmentedSession() {
        if (finishing) close();
        else failed();
    }

    @Override
    public void onError(int error) {
        if (finishing) close();
        else failed();
    }

    @Override
    public void onReadyForSpeech(Bundle params) {}

    @Override
    public void onBeginningOfSpeech() {}

    @Override
    public void onRmsChanged(float rms) {}

    @Override
    public void onBufferReceived(byte[] buffer) {}

    @Override
    public void onEndOfSpeech() {}

    @Override
    public void onEvent(int event, Bundle data) {}
}
