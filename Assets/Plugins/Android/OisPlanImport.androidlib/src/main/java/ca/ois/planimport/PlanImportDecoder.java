package ca.ois.planimport;

import android.annotation.TargetApi;
import android.graphics.Bitmap;
import android.graphics.BitmapFactory;
import android.graphics.Color;
import android.graphics.ColorSpace;
import android.graphics.ImageDecoder;
import android.graphics.Matrix;
import android.graphics.pdf.PdfRenderer;
import android.media.ExifInterface;
import android.os.Build;
import android.os.ParcelFileDescriptor;
import android.util.Size;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;

public final class PlanImportDecoder {
    private static final int PDF = 0;
    private static final int PNG = 1;
    private static final int JPEG = 2;
    private static final int MAX_PAGES = 40;
    private static final int MAX_PIXELS = 24_000_000;
    private static final int MAX_SIDE = 2048;

    private PlanImportDecoder() {}

    public static String inspect(String path, int kind) {
        try {
            if (kind == PDF) {
                try (PdfRenderer document = openPdf(new File(path))) {
                    return "{\"PageCount\":" + pageCount(document) + "}";
                }
            }

            imageBounds(new File(path), kind);
            return "{\"PageCount\":1}";
        } catch (PlanException error) {
            return "{\"Error\":\"" + error.getMessage() + "\"}";
        } catch (SecurityException error) {
            return kind == PDF ? "{\"Error\":\"The PDF is encrypted or inaccessible.\"}"
                : "{\"Error\":\"The image could not be opened.\"}";
        } catch (IOException | RuntimeException error) {
            return kind == PDF ? "{\"Error\":\"The PDF could not be opened.\"}"
                : "{\"Error\":\"The image could not be opened.\"}";
        }
    }

    public static String render(String path, int kind, int page, int maxSide, String outputPath) {
        if (maxSide < 1 || maxSide > MAX_SIDE || page < 0 || (kind != PDF && page != 0))
            return "The preview request is out of range.";

        File output = new File(outputPath);
        Bitmap bitmap = null;
        boolean written = false;
        try {
            File source = new File(path);
            bitmap = kind == PDF ? renderPdf(source, page, maxSide) : renderImage(source, kind, maxSide);
            if (bitmap.getWidth() > maxSide || bitmap.getHeight() > maxSide)
                return "The preview exceeds the size limit.";

            try (FileOutputStream stream = new FileOutputStream(output)) {
                if (!bitmap.compress(Bitmap.CompressFormat.PNG, 100, stream))
                    return "The page preview could not be saved.";
            }
            written = true;
            return null;
        } catch (PlanException error) {
            return error.getMessage();
        } catch (SecurityException error) {
            return kind == PDF ? "The PDF is encrypted or inaccessible." : "The image could not be opened.";
        } catch (IOException | RuntimeException error) {
            return "The page preview could not be rendered.";
        } finally {
            if (bitmap != null) bitmap.recycle();
            if (!written) output.delete();
        }
    }

    // Fractions are relative to the already upright displayed PDF page. Only the
    // selected region is rasterized, keeping a small drawing legible on a large sheet.
    public static String renderRegion(String path, int pageIndex, int maxSide,
        double left, double top, double right, double bottom, String outputPath) {
        if (pageIndex < 0 || maxSide < 1 || maxSide > MAX_SIDE ||
            !Double.isFinite(left) || !Double.isFinite(top) || !Double.isFinite(right) || !Double.isFinite(bottom) ||
            left < 0 || top < 0 || right > 1 || bottom > 1 || right - left < .00001 || bottom - top < .00001)
            return "The PDF region request is out of range.";
        Bitmap bitmap = null;
        File output = new File(outputPath);
        boolean written = false;
        try (PdfRenderer document = openPdf(new File(path))) {
            if (pageIndex >= pageCount(document)) return "The PDF page is unavailable.";
            try (PdfRenderer.Page page = document.openPage(pageIndex)) {
                double width = page.getWidth() * (right - left);
                double height = page.getHeight() * (bottom - top);
                if (width <= 0 || height <= 0) return "The PDF page size is invalid.";
                double scale = maxSide / Math.max(width, height);
                int pixelsWide = Math.max(1, (int)Math.round(width * scale));
                int pixelsHigh = Math.max(1, (int)Math.round(height * scale));
                bitmap = Bitmap.createBitmap(pixelsWide, pixelsHigh, Bitmap.Config.ARGB_8888);
                bitmap.eraseColor(Color.WHITE);
                double fullWidth = page.getWidth() * scale, fullHeight = page.getHeight() * scale;
                Matrix transform = new Matrix();
                transform.setValues(new float[] {
                    (float)scale, 0, (float)(-left * fullWidth),
                    0, (float)scale, (float)(-top * fullHeight),
                    0, 0, 1
                });
                page.render(bitmap, null, transform, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY);
                try (FileOutputStream stream = new FileOutputStream(output)) {
                    if (!bitmap.compress(Bitmap.CompressFormat.PNG, 100, stream)) return "The PDF region could not be saved.";
                }
                written = true;
                return null;
            }
        } catch (IOException | RuntimeException error) {
            return "The PDF region could not be rendered.";
        } finally {
            if (bitmap != null) bitmap.recycle();
            if (!written) output.delete();
        }
    }

    private static PdfRenderer openPdf(File source) throws IOException {
        ParcelFileDescriptor descriptor = ParcelFileDescriptor.open(source, ParcelFileDescriptor.MODE_READ_ONLY);
        try {
            return new PdfRenderer(descriptor);
        } catch (IOException | RuntimeException error) {
            try {
                descriptor.close();
            } catch (IOException closeError) {
                error.addSuppressed(closeError);
            }
            throw error;
        }
    }

    private static int pageCount(PdfRenderer document) throws PlanException {
        int count = document.getPageCount();
        if (count < 1) throw new PlanException("The PDF has no pages.");
        if (count > MAX_PAGES) throw new PlanException("A PDF may contain at most 40 pages.");
        return count;
    }

    private static Bitmap renderPdf(File source, int pageIndex, int maxSide) throws IOException {
        try (PdfRenderer document = openPdf(source)) {
            if (pageIndex >= pageCount(document)) throw new PlanException("The PDF page is unavailable.");
            try (PdfRenderer.Page page = document.openPage(pageIndex)) {
                int width = page.getWidth();
                int height = page.getHeight();
                if (width < 1 || height < 1) throw new PlanException("The PDF page size is invalid.");

                Size size = scaledSize(width, height, maxSide, true);
                Bitmap bitmap = Bitmap.createBitmap(size.getWidth(), size.getHeight(), Bitmap.Config.ARGB_8888);
                try {
                    bitmap.eraseColor(Color.WHITE);
                    page.render(bitmap, null, null, PdfRenderer.Page.RENDER_MODE_FOR_DISPLAY);
                    return bitmap;
                } catch (RuntimeException error) {
                    bitmap.recycle();
                    throw error;
                }
            }
        }
    }

    private static Size imageBounds(File source, int kind) throws PlanException {
        BitmapFactory.Options metadata = new BitmapFactory.Options();
        metadata.inJustDecodeBounds = true;
        BitmapFactory.decodeFile(source.getPath(), metadata);
        String expected = kind == PNG ? "image/png" : kind == JPEG ? "image/jpeg" : "";
        if (!expected.equals(metadata.outMimeType) || metadata.outWidth < 1 || metadata.outHeight < 1)
            throw new PlanException("The PNG or JPEG header is invalid.");
        if ((long) metadata.outWidth * metadata.outHeight > MAX_PIXELS)
            throw new PlanException("The image exceeds 24 megapixels.");
        return new Size(metadata.outWidth, metadata.outHeight);
    }

    private static Bitmap renderImage(File source, int kind, int maxSide) throws IOException {
        Size size = imageBounds(source, kind);
        if (Build.VERSION.SDK_INT >= 28) return Decoder28.render(source, maxSide);

        BitmapFactory.Options options = new BitmapFactory.Options();
        options.inScaled = false;
        options.inPreferredConfig = Bitmap.Config.ARGB_8888;
        options.inPreferredColorSpace = ColorSpace.get(ColorSpace.Named.SRGB);
        int longest = Math.max(size.getWidth(), size.getHeight());
        for (options.inSampleSize = 1; (longest + options.inSampleSize - 1) / options.inSampleSize > maxSide;
             options.inSampleSize *= 2) {
            // The legacy decoder only downsamples reliably by powers of two.
        }

        Matrix orientation = kind == JPEG ? jpegOrientation(source) : new Matrix();
        Bitmap decoded = BitmapFactory.decodeFile(source.getPath(), options);
        if (decoded == null) throw new PlanException("The image could not be decoded.");
        if (orientation.isIdentity()) return decoded;
        try {
            return Bitmap.createBitmap(decoded, 0, 0, decoded.getWidth(), decoded.getHeight(), orientation, true);
        } finally {
            decoded.recycle();
        }
    }

    private static Matrix jpegOrientation(File source) throws IOException {
        ExifInterface exif = new ExifInterface(source.getPath());
        Matrix transform = new Matrix();
        switch (exif.getAttributeInt(ExifInterface.TAG_ORIENTATION, ExifInterface.ORIENTATION_NORMAL)) {
            case ExifInterface.ORIENTATION_FLIP_HORIZONTAL: transform.setScale(-1, 1); break;
            case ExifInterface.ORIENTATION_ROTATE_180: transform.setRotate(180); break;
            case ExifInterface.ORIENTATION_FLIP_VERTICAL: transform.setScale(1, -1); break;
            case ExifInterface.ORIENTATION_TRANSPOSE:
                transform.setRotate(90);
                transform.postScale(-1, 1);
                break;
            case ExifInterface.ORIENTATION_ROTATE_90: transform.setRotate(90); break;
            case ExifInterface.ORIENTATION_TRANSVERSE:
                transform.setRotate(-90);
                transform.postScale(-1, 1);
                break;
            case ExifInterface.ORIENTATION_ROTATE_270: transform.setRotate(-90); break;
            default: break;
        }
        return transform;
    }

    private static Size scaledSize(int width, int height, int maxSide, boolean upscale) {
        double scale = (double) maxSide / Math.max(width, height);
        if (!upscale) scale = Math.min(scale, 1);
        return new Size(Math.max(1, (int) Math.round(width * scale)),
            Math.max(1, (int) Math.round(height * scale)));
    }

    @TargetApi(28)
    private static final class Decoder28 {
        static Bitmap render(File source, int maxSide) throws IOException {
            return ImageDecoder.decodeBitmap(ImageDecoder.createSource(source), (decoder, info, input) -> {
                Size original = info.getSize();
                Size size = scaledSize(original.getWidth(), original.getHeight(), maxSide, false);
                decoder.setTargetSize(size.getWidth(), size.getHeight());
                decoder.setAllocator(ImageDecoder.ALLOCATOR_SOFTWARE);
                decoder.setTargetColorSpace(ColorSpace.get(ColorSpace.Named.SRGB));
            });
        }
    }

    private static final class PlanException extends IOException {
        PlanException(String message) { super(message); }
    }
}
