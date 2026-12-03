package dev.oderyn.ctrldesk;

import android.annotation.TargetApi;
import android.content.Intent;
import android.os.Bundle;
import android.os.ParcelFileDescriptor;
import android.speech.RecognitionService;
import android.speech.RecognitionSupport;
import android.speech.RecognizerIntent;
import android.speech.SpeechRecognizer;

import java.io.IOException;
import java.util.ArrayList;
import java.util.Collections;
import java.util.zip.CRC32;

/** Instrumentation APK only. Never opens a microphone or attempts to recognize acoustic content. */
@TargetApi(33)
public class SyntheticSpeechService extends RecognitionService {
    private ParcelFileDescriptor pcm;

    public static final class IgnoresSource extends SyntheticSpeechService {}

    @Override
    public void onCheckRecognitionSupport(Intent i, SupportCallback cb) {
        cb.onSupportResult(
                new RecognitionSupport.Builder().addInstalledOnDeviceLanguage("ko-KR").build());
    }

    private static Bundle result(String value) {
        Bundle b = new Bundle();
        b.putStringArrayList(
                SpeechRecognizer.RESULTS_RECOGNITION,
                new ArrayList<>(Collections.singletonList(value)));
        return b;
    }

    @Override
    protected void onStartListening(Intent i, Callback cb) {
        // Attribute this supplied stream to its caller, as a recognition service must on API 33.
        createContext(
                new android.content.ContextParams.Builder()
                        .setNextAttributionSource(cb.getCallingAttributionSource())
                        .build());
        pcm = i.getParcelableExtra(RecognizerIntent.EXTRA_AUDIO_SOURCE, ParcelFileDescriptor.class);
        if (this instanceof IgnoresSource || pcm == null) return;
        final ParcelFileDescriptor source = pcm;
        new Thread(
                        () -> {
                            long count = 0;
                            boolean partial = false;
                            CRC32 crc = new CRC32();
                            try (ParcelFileDescriptor.AutoCloseInputStream in =
                                    new ParcelFileDescriptor.AutoCloseInputStream(source)) {
                                byte[] data = new byte[1600];
                                for (int n; (n = in.read(data)) >= 0; ) {
                                    crc.update(data, 0, n);
                                    count += n;
                                    if (!partial && count > 4000) {
                                        partial = true;
                                        cb.partialResults(result("synthetic partial"));
                                    }
                                }
                                cb.segmentResults(
                                        result("synthetic PCM " + count + " " + crc.getValue()));
                                cb.endOfSegmentedSession();
                            } catch (Exception stopped) {
                                /* Test client cancelled, or the pipe already closed. */
                            }
                        },
                        "Synthetic PCM consumer")
                .start();
    }

    @Override
    protected void onCancel(Callback c) {
        closePipe();
    }

    @Override
    protected void onStopListening(Callback c) {
        closePipe();
    }

    @Override
    public void onDestroy() {
        closePipe();
        super.onDestroy();
    }

    private void closePipe() {
        if (pcm != null)
            try {
                pcm.close();
            } catch (IOException ignored) {
            }
    }
}
