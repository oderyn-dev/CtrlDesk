package dev.oderyn.ctrldesk;

import android.content.ContentResolver;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Matrix;
import android.media.ExifInterface;
import android.net.Uri;

import com.google.android.gms.tasks.Tasks;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.text.Text;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.korean.KoreanTextRecognizerOptions;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.concurrent.TimeUnit;

final class CardImages {
    private static final int LONG_SIDE = 2000;
    static final int MAX_STORED_BYTES = 768 * 1024;

    static void prepare(ContentResolver resolver, Uri source, File target) throws IOException {
        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inJustDecodeBounds = true;
        try (InputStream stream = resolver.openInputStream(source)) {
            BitmapFactory.decodeStream(stream, null, options);
        }
        if (options.outWidth <= 0 || options.outHeight <= 0)
            throw new IOException("사진을 읽을 수 없습니다.");
        int sample = 1;
        while (Math.max(options.outWidth, options.outHeight) / sample > LONG_SIDE * 1.5)
            sample *= 2;
        options.inJustDecodeBounds = false;
        options.inSampleSize = sample;
        Bitmap bitmap;
        try (InputStream stream = resolver.openInputStream(source)) {
            bitmap = BitmapFactory.decodeStream(stream, null, options);
        }
        if (bitmap == null) throw new IOException("사진을 읽을 수 없습니다.");
        try {
            int orientation = ExifInterface.ORIENTATION_NORMAL;
            try (InputStream stream = resolver.openInputStream(source)) {
                if (stream != null)
                    orientation =
                            new ExifInterface(stream)
                                    .getAttributeInt(
                                            ExifInterface.TAG_ORIENTATION,
                                            ExifInterface.ORIENTATION_NORMAL);
            } catch (IOException ignored) {
                /* Containers without EXIF use their decoded orientation. */
            }
            Matrix transform = new Matrix();
            float scale =
                    Math.min(
                            1f,
                            (float) LONG_SIDE / Math.max(bitmap.getWidth(), bitmap.getHeight()));
            transform.setScale(scale, scale);
            switch (orientation) {
                case ExifInterface.ORIENTATION_FLIP_HORIZONTAL:
                    transform.postScale(-1, 1);
                    break;
                case ExifInterface.ORIENTATION_ROTATE_180:
                    transform.postRotate(180);
                    break;
                case ExifInterface.ORIENTATION_FLIP_VERTICAL:
                    transform.postScale(1, -1);
                    break;
                case ExifInterface.ORIENTATION_TRANSPOSE:
                    transform.postRotate(90);
                    transform.postScale(-1, 1);
                    break;
                case ExifInterface.ORIENTATION_ROTATE_90:
                    transform.postRotate(90);
                    break;
                case ExifInterface.ORIENTATION_TRANSVERSE:
                    transform.postRotate(270);
                    transform.postScale(-1, 1);
                    break;
                case ExifInterface.ORIENTATION_ROTATE_270:
                    transform.postRotate(270);
                    break;
                default:
                    break;
            }
            if (!transform.isIdentity()) {
                Bitmap adjusted =
                        Bitmap.createBitmap(
                                bitmap,
                                0,
                                0,
                                bitmap.getWidth(),
                                bitmap.getHeight(),
                                transform,
                                true);
                if (adjusted != bitmap) {
                    bitmap.recycle();
                    bitmap = adjusted;
                }
            }
            ByteArrayOutputStream buffer = new ByteArrayOutputStream();
            while (true) {
                buffer.reset();
                if (!bitmap.compress(Bitmap.CompressFormat.JPEG, 86, buffer))
                    throw new IOException("사진을 변환할 수 없습니다.");
                if (buffer.size() <= MAX_STORED_BYTES) break;
                Bitmap smaller =
                        Bitmap.createScaledBitmap(
                                bitmap,
                                Math.max(1, bitmap.getWidth() * 3 / 4),
                                Math.max(1, bitmap.getHeight() * 3 / 4),
                                true);
                bitmap.recycle();
                bitmap = smaller;
            }
            try (FileOutputStream output = new FileOutputStream(target)) {
                buffer.writeTo(output);
            }
        } finally {
            bitmap.recycle();
        }
    }

    // Called on the image worker. The Korean on-device model includes Latin characters.
    static String recognize(File jpeg) throws Exception {
        Bitmap bitmap = BitmapFactory.decodeFile(jpeg.getPath());
        if (bitmap == null) throw new IOException("저장한 사진을 읽을 수 없습니다.");
        TextRecognizer recognizer = null;
        try {
            recognizer =
                    TextRecognition.getClient(new KoreanTextRecognizerOptions.Builder().build());
            Text text =
                    Tasks.await(
                            recognizer.process(InputImage.fromBitmap(bitmap, 0)),
                            45,
                            TimeUnit.SECONDS);
            return text.getText();
        } finally {
            if (recognizer != null) recognizer.close();
            // An expired task may still be unwinding native code that holds this bitmap.
        }
    }
}
