package ca.ois.planimport;

import android.graphics.Bitmap;
import android.graphics.Point;
import android.graphics.Rect;
import com.google.android.gms.tasks.Task;
import com.google.mlkit.vision.common.InputImage;
import com.google.mlkit.vision.text.Text;
import com.google.mlkit.vision.text.TextRecognition;
import com.google.mlkit.vision.text.TextRecognizer;
import com.google.mlkit.vision.text.latin.TextRecognizerOptions;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.ScheduledFuture;
import java.util.concurrent.ScheduledThreadPoolExecutor;
import java.util.concurrent.TimeUnit;

/** One retained, request-scoped OCR job; coordinates use the supplied top-down raster. */
public final class PlanTextRecognition {
    private static final int MAX_SIDE = 2048;
    private static final int MAX_LINES = 1000;
    private static final int MAX_WORDS = 8000;
    private static final int MAX_TEXT_CHARS = 2048;
    private static final int MAX_JSON_BYTES = 1024 * 1024;
    private static final Object LOCK = new Object();
    private static final ExecutorService WORK = Executors.newSingleThreadExecutor(runnable -> {
        Thread thread = new Thread(runnable, "OIS text recognition");
        thread.setDaemon(true);
        return thread;
    });
    private static final ScheduledThreadPoolExecutor TIMER = new ScheduledThreadPoolExecutor(1, runnable -> {
        Thread thread = new Thread(runnable, "OIS text recognition timeout");
        thread.setDaemon(true);
        return thread;
    });
    private static Job active;
    private static int nextId = 1;

    static { TIMER.setRemoveOnCancelPolicy(true); }

    private PlanTextRecognition() {}

    /** The byte array is a tightly packed, top-down grayscale raster, already orientation-normalized. */
    public static int start(byte[] topDownLuminance, int width, int height, int timeoutMs) {
        if (topDownLuminance == null || width < 1 || height < 1 || width > MAX_SIDE || height > MAX_SIDE ||
            topDownLuminance.length != (long) width * height || timeoutMs < 1) return 0;

        final Job job;
        synchronized (LOCK) {
            if (active != null) return 0;
            job = new Job(nextId, width, height);
            nextId = nextId == Integer.MAX_VALUE ? 1 : nextId + 1;
            active = job;
        }

        try {
            final byte[] ownedLuminance = topDownLuminance.clone();
            job.deadline = TIMER.schedule(() -> stop(job, "Text recognition timed out.", false),
                timeoutMs, TimeUnit.MILLISECONDS);
            WORK.execute(() -> recognize(job, ownedLuminance));
        } catch (RuntimeException | OutOfMemoryError error) {
            finish(job, packet(job, "Text recognition could not start.", false));
        }
        return job.id;
    }

    /** Returns null while pending. A terminal packet remains available until release. */
    public static String poll(int id) {
        synchronized (LOCK) {
            return active != null && active.id == id && !active.released ? active.packet : null;
        }
    }

    /** Publishes cancellation promptly; ML Kit retains ownership of its input until its Task completes. */
    public static void cancel(int id) {
        synchronized (LOCK) {
            if (active != null && active.id == id) stop(active, null, true);
        }
    }

    /** Abandons the packet. The slot becomes reusable only after native resource cleanup completes. */
    public static void release(int id) {
        synchronized (LOCK) {
            if (active == null || active.id != id) return;
            active.released = true;
            active.stopped = true;
            active.packet = null;
            if (active.finished) active = null;
        }
    }

    private static void stop(Job job, String error, boolean canceled) {
        synchronized (LOCK) {
            if (active != job || job.finished || job.packet != null || job.released) return;
            job.stopped = true;
            job.packet = packet(job, error, canceled);
        }
    }

    private static boolean stopped(Job job) {
        synchronized (LOCK) {
            return active != job || job.stopped || job.released;
        }
    }

    private static void recognize(Job job, byte[] luminance) {
        Bitmap bitmap = null;
        TextRecognizer recognizer = null;
        Task<Text> task = null;
        String result = null;
        try {
            if (stopped(job)) return;
            int[] pixels = new int[luminance.length];
            for (int index = 0; index < pixels.length; index++) {
                if ((index & 65535) == 0 && stopped(job)) return;
                int value = luminance[index] & 255;
                pixels[index] = 0xff000000 | value << 16 | value << 8 | value;
            }
            bitmap = Bitmap.createBitmap(pixels, job.width, job.height, Bitmap.Config.ARGB_8888);
            if (stopped(job)) return;
            recognizer = TextRecognition.getClient(TextRecognizerOptions.DEFAULT_OPTIONS);
            if (stopped(job)) return;
            task = recognizer.process(InputImage.fromBitmap(bitmap, 0));
            // This dedicated worker owns both resources through actual Task completion.
            // Logical cancel/timeout is published independently by the timer/JNI thread.
            awaitCompletion(task);
            if (!stopped(job)) {
                if (task.isCanceled()) result = packet(job, null, true);
                else if (!task.isSuccessful()) result = packet(job, "Text recognition failed.", false);
                else result = textPacket(job, task.getResult());
            }
        } catch (ResultLimitException error) {
            result = packet(job, error.getMessage(), false);
        } catch (OutOfMemoryError error) {
            result = packet(job, "There is not enough memory for text recognition.", false);
        } catch (RuntimeException error) {
            result = packet(job, "The recognized text could not be read.", false);
        } finally {
            if (task != null) awaitCompletion(task);
            try {
                cleanup(bitmap, recognizer);
            } finally {
                finish(job, result);
            }
        }
    }

    private static void awaitCompletion(Task<Text> task) {
        boolean interrupted = false;
        while (!task.isComplete()) {
            try {
                Thread.sleep(20);
            } catch (InterruptedException ignored) {
                // An interrupt does not cancel ML Kit and cannot relinquish its bitmap.
                interrupted = true;
            }
        }
        if (interrupted) Thread.currentThread().interrupt();
    }

    private static void cleanup(Bitmap bitmap, TextRecognizer recognizer) {
        try {
            if (recognizer != null) recognizer.close();
        } catch (RuntimeException ignored) {
            // Always release the input, even if the provider rejects close.
        } finally {
            try {
                if (bitmap != null) bitmap.recycle();
            } catch (RuntimeException ignored) {
                // Completion must still release the retained job slot.
            }
        }
    }

    private static void finish(Job job, String result) {
        synchronized (LOCK) {
            job.finished = true;
            if (job.deadline != null) job.deadline.cancel(false);
            if (active != job) return;
            if (job.released) active = null;
            else if (job.packet == null) job.packet = result != null ? result
                : packet(job, "Text recognition did not return a result.", false);
        }
    }

    private static String textPacket(Job job, Text text) throws ResultLimitException {
        if (text == null) return packet(job, "Text recognition did not return a result.", false);
        Json output = new Json();
        output.add("{\"Width\":" + job.width + ",\"Height\":" + job.height + ",\"Lines\":[");
        int count = 0;
        int totalWords = 0;
        for (Text.TextBlock block : text.getTextBlocks()) {
            for (Text.Line line : block.getLines()) {
                if (stopped(job)) return null;
                checkText(line.getText());
                if (line.getText().isEmpty()) continue;
                Point[] points = corners(job, line.getCornerPoints(), line.getBoundingBox());
                if (++count > MAX_LINES) throw new ResultLimitException("Text recognition exceeds the 1000-line limit.");
                if (count > 1) output.add(",");
                output.add("{\"Text\":");
                output.quoted(line.getText());
                writePoints(output, points);
                output.add(",\"Words\":[");
                int words = 0;
                for (Text.Element word : line.getElements()) {
                    checkText(word.getText());
                    if (word.getText().isEmpty()) continue;
                    Point[] wordPoints = corners(job, word.getCornerPoints(), word.getBoundingBox());
                    if (++totalWords > MAX_WORDS)
                        throw new ResultLimitException("Text recognition exceeds the 8000-word limit.");
                    if (words++ > 0) output.add(",");
                    output.add("{\"Text\":");
                    output.quoted(word.getText());
                    writePoints(output, wordPoints);
                    output.add("}");
                }
                output.add("]}");
            }
        }
        output.add("],\"Error\":null,\"Canceled\":false}");
        return output.toString();
    }

    private static void checkText(String text) throws ResultLimitException {
        if (text == null || text.length() > MAX_TEXT_CHARS)
            throw new ResultLimitException("Recognized text exceeds the 2048-character limit.");
    }

    private static Point[] corners(Job job, Point[] points, Rect bounds) throws ResultLimitException {
        if (points != null) {
            if (points.length != 4) throw invalidBounds();
            // ML Kit returns TL, TR, BR, BL in the input image's coordinate space.
            long area = 0;
            for (int index = 0; index < 4; index++) {
                Point point = points[index];
                Point next = points[(index + 1) % 4];
                if (point == null || next == null || point.x < 0 || point.y < 0 ||
                    point.x > job.width || point.y > job.height) throw invalidBounds();
                area += (long) point.x * next.y - (long) next.x * point.y;
            }
            if (area <= 0) throw invalidBounds();
            return points;
        }
        if (bounds == null || bounds.left < 0 || bounds.top < 0 || bounds.right > job.width ||
            bounds.bottom > job.height || bounds.right <= bounds.left || bounds.bottom <= bounds.top)
            throw invalidBounds();
        return new Point[] {new Point(bounds.left, bounds.top), new Point(bounds.right, bounds.top),
            new Point(bounds.right, bounds.bottom), new Point(bounds.left, bounds.bottom)};
    }

    private static ResultLimitException invalidBounds() {
        return new ResultLimitException("Text recognition returned invalid raster coordinates.");
    }

    private static void writePoints(Json output, Point[] points) throws ResultLimitException {
        output.add(",\"Points\":[");
        for (int index = 0; index < 4; index++) {
            if (index != 0) output.add(",");
            output.add("{\"X\":" + points[index].x + ",\"Y\":" + points[index].y + "}");
        }
        output.add("]");
    }

    private static String packet(Job job, String error, boolean canceled) {
        // All callers pass fixed, ASCII messages, so this terminal packet is always small.
        return "{\"Width\":" + job.width + ",\"Height\":" + job.height + ",\"Lines\":[],\"Error\":" +
            (error == null ? "null" : "\"" + error + "\"") + ",\"Canceled\":" + canceled + "}";
    }

    private static final class Job {
        final int id;
        final int width;
        final int height;
        boolean stopped;
        boolean released;
        boolean finished;
        String packet;
        volatile ScheduledFuture<?> deadline;

        Job(int id, int width, int height) {
            this.id = id;
            this.width = width;
            this.height = height;
        }
    }

    /** ASCII-only JSON makes the byte limit exact, including escaped Unicode text. */
    private static final class Json {
        private static final char[] HEX = "0123456789abcdef".toCharArray();
        private final StringBuilder value = new StringBuilder();

        void add(String part) throws ResultLimitException {
            if (value.length() > MAX_JSON_BYTES - part.length())
                throw new ResultLimitException("Text recognition output exceeds the 1 MiB limit.");
            value.append(part);
        }

        void quoted(String text) throws ResultLimitException {
            add("\"");
            for (int index = 0; index < text.length(); index++) {
                char character = text.charAt(index);
                if (character == '"' || character == '\\') add("\\" + character);
                else if (character < 0x20 || character > 0x7e) add(new String(new char[] {
                    '\\', 'u', HEX[character >>> 12 & 15], HEX[character >>> 8 & 15],
                    HEX[character >>> 4 & 15], HEX[character & 15]}));
                else add(String.valueOf(character));
            }
            add("\"");
        }

        @Override public String toString() { return value.toString(); }
    }

    private static final class ResultLimitException extends Exception {
        ResultLimitException(String message) { super(message); }
    }
}
