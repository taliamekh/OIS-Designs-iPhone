#import <Foundation/Foundation.h>
#import <UIKit/UIKit.h>
#import <PDFKit/PDFKit.h>
#import <PhotosUI/PhotosUI.h>
#import <ImageIO/ImageIO.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdlib>
#include <cstring>

extern "C" UIView *UnityGetGLView(void);

static const NSInteger MaxDocuments = 20;
static const NSInteger MaxPdfPages = 40;
static const NSUInteger MaxBytes = 25 * 1024 * 1024;
static const int64_t MaxPixels = 24000000;
static const int MaxSide = 2048;
static const int Pdf = 0, Png = 1, Jpeg = 2;
static NSString *const SizeError = @"The batch exceeds 25 MiB.";
static NSString *const ReadError = @"The file could not be read.";

static NSString *Json(NSDictionary *packet)
{
    NSData *data = [NSJSONSerialization dataWithJSONObject:packet options:0 error:NULL];
    return data ? [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding] : nil;
}

static NSURL *LocalURL(const char *path)
{
    NSString *localPath = path ? [NSString stringWithUTF8String:path] : nil;
    return localPath.length ? [NSURL fileURLWithPath:localPath] : nil;
}

static char *CopyUTF8(NSString *value)
{
    const char *utf8 = value.UTF8String;
    return utf8 ? strdup(utf8) : nullptr;
}

@interface OISPlanPickRequest : NSObject<PHPickerViewControllerDelegate, UIDocumentPickerDelegate, UIAdaptivePresentationControllerDelegate>
@property(nonatomic) int32_t requestId;
@property(nonatomic, strong) NSURL *directory;
@property(nonatomic, weak) UIViewController *picker;
@property(nonatomic) BOOL photos;
@property(atomic, strong) NSProgress *photoLoad;
@property(nonatomic) BOOL copying;
@property(atomic) BOOL canceled;
@property(atomic, strong) NSFileCoordinator *coordinator;
@property(atomic, copy) NSString *result;
- (void)present;
- (void)cancel;
@end

@implementation OISPlanPickRequest

- (void)complete:(BOOL)canceled files:(NSArray *)files errors:(NSArray *)errors
{
    @synchronized (self) {
        if (self.result) return;
        self.result = Json(@{@"Canceled": @(canceled), @"Files": files, @"Errors": errors})
            ?: @"{\"Errors\":[\"The file selection could not be read.\"]}";
    }
}

- (void)fail:(NSString *)message
{
    [self complete:NO files:@[] errors:@[message]];
}

- (void)present
{
    if (self.canceled) {
        [self complete:YES files:@[] errors:@[]];
        return;
    }

    NSString *cache = NSSearchPathForDirectoriesInDomains(NSCachesDirectory, NSUserDomainMask, YES).firstObject;
    NSString *cacheRoot = [[cache stringByResolvingSymlinksInPath] stringByAppendingString:@"/"];
    NSString *directory = [[self.directory.path stringByStandardizingPath] stringByResolvingSymlinksInPath];
    BOOL isDirectory = NO;
    if (!cacheRoot || ![directory hasPrefix:cacheRoot] ||
        ![[NSFileManager defaultManager] fileExistsAtPath:directory isDirectory:&isDirectory] || !isDirectory) {
        [self fail:@"Private import storage is unavailable."];
        return;
    }

    UIViewController *owner = UnityGetGLView().window.rootViewController;
    if (!owner.viewIfLoaded.window || owner.isBeingDismissed || owner.presentedViewController) {
        [self fail:@"The file picker could not open."];
        return;
    }

    if (self.photos) {
        PHPickerConfiguration *config = [[PHPickerConfiguration alloc] init];
        config.filter = PHPickerFilter.imagesFilter;
        config.selectionLimit = MaxDocuments;
        PHPickerViewController *photos = [[PHPickerViewController alloc] initWithConfiguration:config];
        photos.delegate = self;
        self.picker = photos;
        [owner presentViewController:photos animated:YES completion:nil];
        photos.presentationController.delegate = self;
        return;
    }

    UIDocumentPickerViewController *picker = [[UIDocumentPickerViewController alloc]
        initForOpeningContentTypes:@[UTTypePDF, UTTypePNG, UTTypeJPEG] asCopy:NO];
    picker.allowsMultipleSelection = YES;
    picker.delegate = self;
    self.picker = picker;
    [owner presentViewController:picker animated:YES completion:nil];
    picker.presentationController.delegate = self;
}

// The provider owns its URL only for the duration of the callback.
// Preserve supported originals. Normalize HEIC and other formats to an upright JPEG.
- (NSString *)stagePhoto:(NSURL *)source to:(NSURL *)target limit:(NSUInteger)limit bytes:(NSUInteger *)bytes
{
    if (!source.isFileURL || self.canceled) return ReadError;
    NSNumber *size = nil;
    if (![source getResourceValue:&size forKey:NSURLFileSizeKey error:NULL]) return ReadError;
    if (size.unsignedLongLongValue > MaxBytes) return SizeError;
    CGImageSourceRef image = CGImageSourceCreateWithURL((__bridge CFURLRef)source, NULL);
    if (!image) return ReadError;
    NSString *type = (__bridge NSString *)CGImageSourceGetType(image);
    if ([type isEqualToString:UTTypeJPEG.identifier] || [type isEqualToString:UTTypePNG.identifier]) {
        CFRelease(image);
        return [self copyStream:source to:target limit:limit bytes:bytes];
    }
    NSDictionary *options = @{(id)kCGImageSourceCreateThumbnailFromImageAlways: @YES,
                              (id)kCGImageSourceCreateThumbnailWithTransform: @YES,
                              (id)kCGImageSourceThumbnailMaxPixelSize: @4096};
    CGImageRef frame = CGImageSourceCreateThumbnailAtIndex(image, 0, (__bridge CFDictionaryRef)options);
    CFRelease(image);
    if (!frame) return ReadError;
    NSData *data = UIImageJPEGRepresentation([UIImage imageWithCGImage:frame], 0.94);
    CGImageRelease(frame);
    if (data.length > limit) return SizeError;
    if (!data.length || self.canceled || ![data writeToURL:target options:NSDataWritingAtomic error:NULL]) return ReadError;
    *bytes = data.length;
    return nil;
}

- (void)loadPhotos:(NSArray<PHPickerResult *> *)results index:(NSUInteger)index
             files:(NSMutableArray *)files errors:(NSMutableArray *)errors left:(NSUInteger)left
{
    if (self.canceled || index >= results.count || !left) {
        if (!left && index < results.count) [errors addObject:SizeError];
        [self complete:self.canceled files:files errors:errors];
        return;
    }
    NSItemProvider *provider = results[index].itemProvider;
    self.photoLoad = [provider loadFileRepresentationForTypeIdentifier:UTTypeImage.identifier
        completionHandler:^(NSURL *source, NSError *error) {
            @autoreleasepool {
                NSURL *target = [self.directory URLByAppendingPathComponent:
                    [[NSUUID UUID].UUIDString stringByAppendingPathExtension:@"source"]];
                NSUInteger bytes = 0;
                NSString *failure = error ? ReadError : [self stagePhoto:source to:target limit:left bytes:&bytes];
                NSString *name = [NSString stringWithFormat:@"Photo %02lu", (unsigned long)index + 1];
                if (failure || self.canceled) {
                    [[NSFileManager defaultManager] removeItemAtURL:target error:NULL];
                    if (!self.canceled) [errors addObject:[NSString stringWithFormat:@"%@ · %@", name, failure]];
                } else {
                    [files addObject:@{@"Path": target.path, @"DisplayName": name}];
                }
                dispatch_async(dispatch_get_main_queue(), ^{
                    self.photoLoad = nil;
                    [self loadPhotos:results index:index + 1 files:files errors:errors left:left - bytes];
                });
            }
        }];
}

- (void)picker:(PHPickerViewController *)picker didFinishPicking:(NSArray<PHPickerResult *> *)results
{
    if (self.result || self.copying) return;
    self.copying = YES;
    [picker dismissViewControllerAnimated:YES completion:^{
        if (!results.count || self.canceled) [self complete:YES files:@[] errors:@[]];
        else [self loadPhotos:results index:0 files:[NSMutableArray array] errors:[NSMutableArray array] left:MaxBytes];
    }];
}

- (void)cancel
{
    self.canceled = YES;
    [self.photoLoad cancel];
    NSFileCoordinator *coordinator = self.coordinator;
    if (coordinator)
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{ [coordinator cancel]; });
    dispatch_async(dispatch_get_main_queue(), ^{
        if (self.copying || self.result) return;
        [self.picker dismissViewControllerAnimated:YES completion:nil];
        [self complete:YES files:@[] errors:@[]];
    });
}

- (void)documentPickerWasCancelled:(UIDocumentPickerViewController *)controller
{
    if (!self.copying) [self complete:YES files:@[] errors:@[]];
}

- (void)presentationControllerDidDismiss:(UIPresentationController *)controller
{
    if (!self.copying) [self complete:YES files:@[] errors:@[]];
}

- (void)documentPicker:(UIDocumentPickerViewController *)controller didPickDocumentsAtURLs:(NSArray<NSURL *> *)urls
{
    if (self.result || self.copying) return;
    if (self.canceled) {
        [self complete:YES files:@[] errors:@[]];
        return;
    }
    if (urls.count == 0) {
        [self fail:@"No files were returned by the file picker."];
        return;
    }
    self.copying = YES;
    dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
        [self copySelected:urls];
    });
}

- (void)copySelected:(NSArray<NSURL *> *)urls
{
    NSMutableArray *files = [NSMutableArray array];
    NSMutableArray *errors = [NSMutableArray array];
    NSUInteger left = MaxBytes;
    NSUInteger index = 0;
    for (NSURL *source in urls) {
        if (self.canceled) break;
        if (index++ == MaxDocuments) {
            [errors addObject:@"Only the first 20 selected files can be imported."];
            break;
        }

        @autoreleasepool {
            NSString *name = [[source.lastPathComponent stringByReplacingOccurrencesOfString:@"\\" withString:@"/"]
                lastPathComponent];
            NSString *label = [[name componentsSeparatedByCharactersInSet:[NSCharacterSet controlCharacterSet]]
                componentsJoinedByString:@""];
            if (label.length == 0) label = [NSString stringWithFormat:@"Selected file %lu", (unsigned long)index];
            if (label.length > 120)
                label = [label substringWithRange:[label rangeOfComposedCharacterSequencesForRange:NSMakeRange(0, 120)]];
            NSURL *target = [self.directory URLByAppendingPathComponent:
                [[NSUUID UUID].UUIDString stringByAppendingPathExtension:@"source"]];
            NSUInteger bytes = 0;
            NSString *failure = left == 0 ? SizeError : [self copy:source to:target limit:left bytes:&bytes];
            if (!failure && !self.canceled) {
                [files addObject:@{@"Path": target.path, @"DisplayName": label}];
                left -= bytes;
            } else {
                [[NSFileManager defaultManager] removeItemAtURL:target error:NULL];
                if (!self.canceled) [errors addObject:[NSString stringWithFormat:@"%@ · %@", label, failure]];
            }
        }
    }
    [self complete:self.canceled files:files errors:errors];
}

- (NSString *)copy:(NSURL *)source to:(NSURL *)target limit:(NSUInteger)limit bytes:(NSUInteger *)bytes
{
    if (!source.isFileURL || self.canceled) return ReadError;
    BOOL scope = [source startAccessingSecurityScopedResource];
    NSFileCoordinator *coordinator = [[NSFileCoordinator alloc] initWithFilePresenter:nil];
    self.coordinator = coordinator;
    __block NSString *failure = ReadError;
    @try {
        if (!self.canceled) {
            [coordinator coordinateReadingItemAtURL:source options:0 error:NULL byAccessor:^(NSURL *localSource) {
                failure = [self copyStream:localSource to:target limit:limit bytes:bytes];
            }];
        }
    } @finally {
        self.coordinator = nil;
        if (scope) [source stopAccessingSecurityScopedResource];
    }
    return failure;
}

- (NSString *)copyStream:(NSURL *)source to:(NSURL *)target limit:(NSUInteger)limit bytes:(NSUInteger *)bytes
{
    NSNumber *knownSize = nil;
    [source getResourceValue:&knownSize forKey:NSURLFileSizeKey error:NULL];
    if (knownSize.unsignedLongLongValue > limit) return SizeError;

    NSInputStream *input = [NSInputStream inputStreamWithURL:source];
    NSOutputStream *output = [NSOutputStream outputStreamToFileAtPath:target.path append:NO];
    if (!input || !output) return ReadError;
    [input open];
    [output open];
    uint8_t buffer[64 * 1024];
    NSUInteger written = 0;
    NSString *failure = nil;
    @try {
        while (!self.canceled) {
            NSInteger count = [input read:buffer maxLength:std::min<NSUInteger>(sizeof(buffer), limit - written + 1)];
            if (count < 0) return ReadError;
            if (count == 0) break;
            if ((NSUInteger)count > limit - written) return SizeError;

            NSInteger offset = 0;
            while (offset < count) {
                NSInteger sent = [output write:buffer + offset maxLength:(NSUInteger)(count - offset)];
                if (sent <= 0) return ReadError;
                offset += sent;
            }
            written += (NSUInteger)count;
        }

        if (written == 0 || self.canceled || input.streamError || output.streamError) failure = ReadError;
        else *bytes = written;
    } @finally {
        [input close];
        [output close];
    }
    return failure;
}

@end

static OISPlanPickRequest *ActiveRequest;

extern "C" __attribute__((visibility("default"))) int32_t OisPlanBeginPick(int32_t requestId, const char *path, int32_t photos)
{
    @autoreleasepool {
        NSURL *directory = LocalURL(path);
        if (!directory) return 0;
        @synchronized ([OISPlanPickRequest class]) {
            if (ActiveRequest) return 0;
            OISPlanPickRequest *request = [[OISPlanPickRequest alloc] init];
            request.requestId = requestId;
            request.directory = directory;
            request.photos = photos != 0;
            ActiveRequest = request;
            dispatch_async(dispatch_get_main_queue(), ^{ [request present]; });
            return 1;
        }
    }
}

extern "C" __attribute__((visibility("default"))) void OisPlanCancelPick(int32_t requestId)
{
    @autoreleasepool {
        OISPlanPickRequest *request = nil;
        @synchronized ([OISPlanPickRequest class]) {
            if (ActiveRequest.requestId == requestId) request = ActiveRequest;
        }
        [request cancel];
    }
}

extern "C" __attribute__((visibility("default"))) char *OisPlanTakePickResult(int32_t requestId)
{
    @autoreleasepool {
        @synchronized ([OISPlanPickRequest class]) {
            if (ActiveRequest.requestId != requestId || !ActiveRequest.result) return nullptr;
            char *result = CopyUTF8(ActiveRequest.result);
            ActiveRequest = nil;
            return result;
        }
    }
}

static PDFDocument *OpenPdf(NSURL *source, NSString **error)
{
    PDFDocument *document = [[PDFDocument alloc] initWithURL:source];
    if (!document) *error = @"The PDF could not be opened.";
    else if (document.isEncrypted || document.isLocked) *error = @"The PDF is encrypted or inaccessible.";
    else if (document.pageCount < 1) *error = @"The PDF has no pages.";
    else if (document.pageCount > MaxPdfPages) *error = @"A PDF may contain at most 40 pages.";
    return *error ? nil : document;
}

static CGImageSourceRef OpenImage(NSURL *source, int kind, NSString **error)
{
    NSString *expected = kind == Png ? UTTypePNG.identifier : kind == Jpeg ? UTTypeJPEG.identifier : nil;
    CGImageSourceRef image = CGImageSourceCreateWithURL((__bridge CFURLRef)source, NULL);
    if (!image) {
        *error = @"The image could not be opened.";
        return nullptr;
    }

    CFStringRef type = CGImageSourceGetType(image);
    if (!expected || !type || ![expected isEqualToString:(__bridge NSString *)type]) {
        *error = @"The PNG or JPEG header is invalid.";
    } else {
        NSDictionary *options = @{(__bridge NSString *)kCGImageSourceShouldCache: @NO};
        NSDictionary *metadata = CFBridgingRelease(CGImageSourceCopyPropertiesAtIndex(image, 0,
            (__bridge CFDictionaryRef)options));
        int64_t width = [metadata[(__bridge NSString *)kCGImagePropertyPixelWidth] longLongValue];
        int64_t height = [metadata[(__bridge NSString *)kCGImagePropertyPixelHeight] longLongValue];
        if (width < 1 || height < 1) *error = @"The PNG or JPEG header is invalid.";
        else if (width > MaxPixels || height > MaxPixels || width * height > MaxPixels)
            *error = @"The image exceeds 24 megapixels.";
    }
    if (!*error) return image;
    CFRelease(image);
    return nullptr;
}

static CGContextRef CreateRasterContext(size_t width, size_t height)
{
    CGColorSpaceRef color = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    if (!color) return nullptr;
    CGContextRef context = CGBitmapContextCreate(NULL, width, height, 8, 0, color,
        (CGBitmapInfo)kCGImageAlphaPremultipliedLast);
    CGColorSpaceRelease(color);
    return context;
}

extern "C" __attribute__((visibility("default"))) char *OisPlanInspect(const char *path, int kind)
{
    @autoreleasepool {
        NSURL *source = LocalURL(path);
        NSString *error = nil;
        NSUInteger count = 0;
        if (!source) {
            error = ReadError;
        } else if (kind == Pdf) {
            PDFDocument *document = OpenPdf(source, &error);
            count = document.pageCount;
        } else {
            CGImageSourceRef image = OpenImage(source, kind, &error);
            if (image) {
                count = 1;
                CFRelease(image);
            }
        }
        return CopyUTF8(Json(error ? @{@"Error": error} : @{@"PageCount": @(count)}));
    }
}

static CGImageRef RenderPdf(NSURL *source, int pageIndex, int maxSide, NSString **error,
    double left = 0, double top = 0, double right = 1, double bottom = 1)
{
    __attribute__((objc_precise_lifetime)) PDFDocument *document = OpenPdf(source, error);
    if (!document) return nullptr;
    if ((NSUInteger)pageIndex >= document.pageCount) {
        *error = @"The PDF page is unavailable.";
        return nullptr;
    }

    __attribute__((objc_precise_lifetime)) PDFPage *page = [document pageAtIndex:(NSUInteger)pageIndex];
    CGPDFPageRef pdfPage = page.pageRef;
    if (!pdfPage) {
        *error = @"The PDF page is unavailable.";
        return nullptr;
    }

    CGRect crop = CGRectIntersection(CGPDFPageGetBoxRect(pdfPage, kCGPDFCropBox),
        CGPDFPageGetBoxRect(pdfPage, kCGPDFMediaBox));
    CGFloat width = CGRectGetWidth(crop), height = CGRectGetHeight(crop);
    if (!std::isfinite(width) || !std::isfinite(height) || width <= 0 || height <= 0) {
        *error = @"The PDF page size is invalid.";
        return nullptr;
    }
    if (CGPDFPageGetRotationAngle(pdfPage) % 180 != 0) std::swap(width, height);
    double regionWidth = width * (right - left), regionHeight = height * (bottom - top);
    double scale = maxSide / std::max(regionWidth, regionHeight);
    double fullWidth = width * scale, fullHeight = height * scale;
    if (!std::isfinite(scale) || scale <= 0 || !std::isfinite(fullWidth) || !std::isfinite(fullHeight) ||
        fullWidth <= 0 || fullHeight <= 0) {
        *error = @"The PDF region size is invalid.";
        return nullptr;
    }
    size_t pixelWidth = (size_t)std::max(1.0, std::round(regionWidth * scale));
    size_t pixelHeight = (size_t)std::max(1.0, std::round(regionHeight * scale));
    CGContextRef context = CreateRasterContext(pixelWidth, pixelHeight);
    if (!context) return nullptr;

    CGRect output = CGRectMake(0, 0, pixelWidth, pixelHeight);
    // Fractions are in the upright, CropBox/MediaBox-intersected page. Use one
    // continuous scale so rounding a narrow region to one output pixel cannot
    // change the full page's aspect ratio or introduce a large centering margin.
    // The expanded rectangle is only a transform; no full-sheet bitmap exists.
    CGRect fullPage = left == 0 && top == 0 && right == 1 && bottom == 1 ? output :
        CGRectMake(-left * fullWidth, -(1.0 - bottom) * fullHeight, fullWidth, fullHeight);
    CGContextSetRGBFillColor(context, 1, 1, 1, 1);
    CGContextFillRect(context, output);
    CGContextClipToRect(context, output);
    CGContextConcatCTM(context, CGPDFPageGetDrawingTransform(pdfPage, kCGPDFCropBox, fullPage, 0, true));
    CGContextClipToRect(context, crop);
    CGContextDrawPDFPage(context, pdfPage);
    CGImageRef image = CGBitmapContextCreateImage(context);
    CGContextRelease(context);
    return image;
}

static CGImageRef RenderImage(NSURL *source, int kind, int maxSide, NSString **error)
{
    CGImageSourceRef image = OpenImage(source, kind, error);
    if (!image) return nullptr;
    NSDictionary *options = @{
        (__bridge NSString *)kCGImageSourceCreateThumbnailFromImageAlways: @YES,
        (__bridge NSString *)kCGImageSourceCreateThumbnailWithTransform: @YES,
        (__bridge NSString *)kCGImageSourceThumbnailMaxPixelSize: @(maxSide),
        (__bridge NSString *)kCGImageSourceShouldCacheImmediately: @YES
    };
    CGImageRef thumbnail = CGImageSourceCreateThumbnailAtIndex(image, 0, (__bridge CFDictionaryRef)options);
    bool complete = CGImageSourceGetStatusAtIndex(image, 0) == kCGImageStatusComplete;
    CFRelease(image);
    CGImageRef result = nullptr;
    if (thumbnail) {
        size_t width = CGImageGetWidth(thumbnail), height = CGImageGetHeight(thumbnail);
        if (complete && width <= (size_t)maxSide && height <= (size_t)maxSide) {
            CGContextRef context = CreateRasterContext(width, height);
            if (context) {
                CGContextDrawImage(context, CGRectMake(0, 0, width, height), thumbnail);
                result = CGBitmapContextCreateImage(context);
                CGContextRelease(context);
            }
        }
        CGImageRelease(thumbnail);
    }
    if (!result) *error = @"The image could not be decoded.";
    return result;
}

// Consumes the image, sharing the same PNG writer and failure cleanup for both
// ordinary previews and direct high-resolution PDF-region renders.
static char *SavePreviewAndRelease(CGImageRef image, NSURL *output, int maxSide)
{
    bool saved = false;
    if (CGImageGetWidth(image) <= (size_t)maxSide && CGImageGetHeight(image) <= (size_t)maxSide) {
        CGImageDestinationRef destination = CGImageDestinationCreateWithURL((__bridge CFURLRef)output,
            (__bridge CFStringRef)UTTypePNG.identifier, 1, NULL);
        if (destination) {
            CGImageDestinationAddImage(destination, image, NULL);
            saved = CGImageDestinationFinalize(destination);
            CFRelease(destination);
        }
    }
    CGImageRelease(image);
    if (saved) return nullptr;
    [[NSFileManager defaultManager] removeItemAtURL:output error:NULL];
    return CopyUTF8(@"The page preview could not be saved.");
}

extern "C" __attribute__((visibility("default"))) char *OisPlanRender(const char *path, int kind,
    int page, int maxSide, const char *outputPath)
{
    @autoreleasepool {
        NSURL *source = LocalURL(path), *output = LocalURL(outputPath);
        if (!source || !output || maxSide < 1 || maxSide > MaxSide || page < 0 || (kind != Pdf && page != 0))
            return CopyUTF8(@"The preview request is out of range.");

        NSString *error = nil;
        CGImageRef image = kind == Pdf ? RenderPdf(source, page, maxSide, &error) :
            RenderImage(source, kind, maxSide, &error);
        if (!image) return CopyUTF8(error ?: @"The page preview could not be rendered.");

        return SavePreviewAndRelease(image, output, maxSide);
    }
}

// Synchronous worker-call ABI, PDF only. Fractions are top-left upright page
// bounds after /Rotate and the effective CropBox, not unrotated PDF user space.
// Returns nullptr on success or caller-owned UTF-8 error (OisPlanFreeString).
extern "C" __attribute__((visibility("default"))) char *OisPlanRenderRegion(const char *path,
    int pageIndex, int maxSide, double left, double top, double right, double bottom, const char *outputPath)
{
    @autoreleasepool {
        NSURL *source = LocalURL(path), *output = LocalURL(outputPath);
        if (!source || !output || pageIndex < 0 || maxSide < 1 || maxSide > MaxSide ||
            !std::isfinite(left) || !std::isfinite(top) || !std::isfinite(right) || !std::isfinite(bottom) ||
            left < 0 || top < 0 || right > 1 || bottom > 1 || right - left < 0.00001 || bottom - top < 0.00001)
            return CopyUTF8(@"The PDF region request is out of range.");

        NSString *error = nil;
        CGImageRef image = RenderPdf(source, pageIndex, maxSide, &error, left, top, right, bottom);
        if (!image) return CopyUTF8(error ?: @"The PDF region could not be rendered.");
        return SavePreviewAndRelease(image, output, maxSide);
    }
}

extern "C" __attribute__((visibility("default"))) void OisPlanFreeString(char *value)
{
    free(value);
}
