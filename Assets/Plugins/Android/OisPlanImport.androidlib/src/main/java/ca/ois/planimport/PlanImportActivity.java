package ca.ois.planimport;

import android.app.Activity;
import android.content.ClipData;
import android.content.ContentResolver;
import android.content.Intent;
import android.content.res.AssetFileDescriptor;
import android.database.Cursor;
import android.net.Uri;
import android.os.Bundle;
import android.os.CancellationSignal;
import android.provider.OpenableColumns;
import org.json.JSONArray;
import org.json.JSONException;
import org.json.JSONObject;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.util.LinkedHashSet;
import java.util.Set;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;

public final class PlanImportActivity extends Activity {
    private static final int PICK_DOCUMENTS = 1;
    private static final int MAX_DOCUMENTS = 20;
    private static final long MAX_BYTES = 25L * 1024 * 1024;
    private static final ExecutorService FILES = Executors.newSingleThreadExecutor();
    private static final String REQUEST_ID = "ca.ois.planimport.request";
    private static final String SIZE_ERROR = "The batch exceeds 25 MiB.";

    private static PickRequest active;
    private PickRequest request;

    public static synchronized boolean beginPick(Activity player, int id, String stagingDirectory) {
        if (active != null || player == null) return false;
        PickRequest pending = new PickRequest(id, new File(stagingDirectory));
        active = pending;
        player.runOnUiThread(() -> {
            if (pending.canceled) {
                pending.complete(true, new JSONArray(), new JSONArray());
                return;
            }

            try {
                File cache = player.getCacheDir().getCanonicalFile();
                File directory = pending.directory.getCanonicalFile();
                if (!directory.isDirectory() ||
                    !directory.getPath().startsWith(cache.getPath() + File.separator)) {
                    pending.fail("Private import storage is unavailable.");
                    return;
                }

                Intent launch = new Intent(player, PlanImportActivity.class);
                launch.putExtra(REQUEST_ID, id);
                player.startActivity(launch);
            } catch (IOException | RuntimeException error) {
                pending.fail("The file picker could not open.");
            }
        });
        return true;
    }

    private static synchronized PickRequest find(int id) {
        return active != null && active.id == id ? active : null;
    }

    public static synchronized String takePickResult(int id) {
        PickRequest pending = find(id);
        if (pending == null || pending.result == null) return null;
        String result = pending.result;
        active = null;
        return result;
    }

    public static void cancelPick(int id) {
        PickRequest pending = find(id);
        if (pending == null) return;
        pending.cancel();
        PlanImportActivity activity = pending.activity;
        if (activity != null) {
            activity.runOnUiThread(() -> {
                if (!pending.copying) {
                    activity.finishActivity(PICK_DOCUMENTS);
                    pending.complete(true, new JSONArray(), new JSONArray());
                    activity.finish();
                }
            });
        }
    }

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        request = find(getIntent().getIntExtra(REQUEST_ID, 0));
        if (request == null || request.result != null) {
            finish();
            return;
        }

        request.activity = this;
        if (request.canceled) {
            if (!request.copying) request.complete(true, new JSONArray(), new JSONArray());
            finish();
            return;
        }
        if (savedInstanceState != null) return;

        Intent choose = new Intent(Intent.ACTION_OPEN_DOCUMENT);
        choose.addCategory(Intent.CATEGORY_OPENABLE);
        choose.setType("*/*");
        choose.putExtra(Intent.EXTRA_MIME_TYPES, new String[] {"application/pdf", "image/png", "image/jpeg"});
        choose.putExtra(Intent.EXTRA_ALLOW_MULTIPLE, true);
        choose.putExtra(Intent.EXTRA_LOCAL_ONLY, true);
        choose.addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION);
        try {
            startActivityForResult(choose, PICK_DOCUMENTS);
        } catch (RuntimeException error) {
            request.fail("The file picker could not open.");
            finish();
        }
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        super.onActivityResult(requestCode, resultCode, data);
        if (requestCode != PICK_DOCUMENTS || request == null || request.result != null) return;
        if (request.canceled || resultCode == RESULT_CANCELED) {
            request.complete(true, new JSONArray(), new JSONArray());
            finish();
            return;
        }
        if (resultCode != RESULT_OK || data == null) {
            request.fail("No files were returned by the file picker.");
            finish();
            return;
        }

        Set<Uri> selected = new LinkedHashSet<>();
        ClipData items = data.getClipData();
        if (items != null) {
            for (int i = 0; i < items.getItemCount() && selected.size() <= MAX_DOCUMENTS; i++) {
                Uri uri = items.getItemAt(i).getUri();
                if (uri != null) selected.add(uri);
            }
        }
        if (data.getData() != null && selected.size() <= MAX_DOCUMENTS) selected.add(data.getData());
        if (selected.isEmpty()) {
            request.fail("No files were returned by the file picker.");
            finish();
            return;
        }

        request.copying = true;
        PickRequest pending = request;
        ContentResolver resolver = getApplicationContext().getContentResolver();
        FILES.execute(() -> {
            pending.copySelected(resolver, selected);
            PlanImportActivity activity = pending.activity;
            if (activity != null) activity.runOnUiThread(activity::finish);
        });
    }

    @Override
    protected void onDestroy() {
        if (request != null && request.activity == this) {
            request.activity = null;
            if (isFinishing() && request.result == null) {
                request.cancel();
                if (!request.copying) request.complete(true, new JSONArray(), new JSONArray());
            }
        }
        super.onDestroy();
    }

    private static final class PickRequest {
        final int id;
        final File directory;
        final CancellationSignal provider = new CancellationSignal();
        volatile PlanImportActivity activity;
        volatile InputStream reading;
        volatile boolean canceled;
        volatile boolean copying;
        volatile String result;

        PickRequest(int id, File directory) {
            this.id = id;
            this.directory = directory;
        }

        void cancel() {
            if (canceled) return;
            canceled = true;
            new Thread(() -> {
                InputStream input = reading;
                if (input != null) {
                    try {
                        input.close();
                    } catch (IOException ignored) {
                        // The copy worker handles any read failure.
                    }
                }
                provider.cancel();
            }, "OIS cancel document read").start();
        }

        synchronized void complete(boolean canceled, JSONArray files, JSONArray errors) {
            if (result != null) return;
            try {
                result = new JSONObject().put("Canceled", canceled)
                    .put("Files", files).put("Errors", errors).toString();
            } catch (JSONException error) {
                result = "{\"Errors\":[\"The file selection could not be read.\"]}";
            }
        }

        void fail(String message) {
            complete(false, new JSONArray(), new JSONArray().put(message));
        }

        void copySelected(ContentResolver resolver, Set<Uri> selected) {
            JSONArray files = new JSONArray();
            JSONArray errors = new JSONArray();
            long left = MAX_BYTES;
            int index = 0;
            byte[] buffer = new byte[64 * 1024];
            for (Uri uri : selected) {
                if (canceled) break;
                if (index++ == MAX_DOCUMENTS) {
                    errors.put("Only the first 20 selected files can be imported.");
                    break;
                }

                File copy = null;
                boolean kept = false;
                String label = "Selected file " + index;
                try {
                    if (!ContentResolver.SCHEME_CONTENT.equals(uri.getScheme()))
                        throw new IOException();
                    label = displayName(resolver, uri, label);
                    if (left == 0) throw new TooLarge();
                    copy = File.createTempFile("plan-", ".source", directory);
                    long bytes = copyBounded(resolver, uri, copy, left, buffer);
                    if (canceled) break;
                    files.put(new JSONObject().put("Path", copy.getPath()).put("DisplayName", label));
                    left -= bytes;
                    kept = true;
                } catch (TooLarge error) {
                    errors.put(label + " · " + SIZE_ERROR);
                } catch (IOException | JSONException | RuntimeException error) {
                    if (!canceled) errors.put(label + " · The file could not be read.");
                } finally {
                    if (!kept && copy != null) copy.delete();
                }
            }

            complete(canceled, files, errors);
        }

        private String displayName(ContentResolver resolver, Uri uri, String fallback) {
            try (Cursor cursor = resolver.query(uri, new String[] {OpenableColumns.DISPLAY_NAME},
                null, null, null, provider)) {
                if (cursor != null && cursor.moveToFirst()) {
                    String name = cursor.getString(0);
                    if (name != null) {
                        // Providers choose this label. Keep paths and control characters out of results.
                        int separator = Math.max(name.lastIndexOf('/'), name.lastIndexOf('\\'));
                        name = name.substring(separator + 1).replaceAll("\\p{Cc}", "").trim();
                        int count = Math.min(120, name.codePointCount(0, name.length()));
                        if (count > 0) return name.substring(0, name.offsetByCodePoints(0, count));
                    }
                }
            } catch (RuntimeException error) {
                provider.throwIfCanceled();
            }
            return fallback;
        }

        private long copyBounded(ContentResolver resolver, Uri uri, File target, long limit, byte[] buffer)
            throws IOException {
            try (AssetFileDescriptor descriptor = resolver.openAssetFileDescriptor(uri, "r", provider)) {
                if (descriptor == null) throw new IOException();
                if (descriptor.getLength() > limit) throw new TooLarge();
                try (InputStream input = descriptor.createInputStream();
                     FileOutputStream output = new FileOutputStream(target)) {
                    reading = input;
                    long written = 0;
                    while (!canceled) {
                        int read = input.read(buffer, 0, (int) Math.min(buffer.length, limit - written + 1));
                        if (read < 0) break;
                        if (read == 0) throw new IOException();
                        if (read > limit - written) throw new TooLarge();
                        output.write(buffer, 0, read);
                        written += read;
                    }
                    if (written == 0 || canceled) throw new IOException();
                    return written;
                } finally {
                    reading = null;
                }
            }
        }
    }

    private static final class TooLarge extends IOException {}
}
