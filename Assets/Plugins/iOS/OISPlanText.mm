#import <Foundation/Foundation.h>
#import <CoreGraphics/CoreGraphics.h>
#import <ImageIO/ImageIO.h>
#import <Vision/Vision.h>
#include <algorithm>
#include <chrono>
#include <cmath>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <limits>

// In-process Apple Vision OCR. No file, network, UIKit, Unity message or main
// thread dependency. Compile with ARC and link Vision/CoreGraphics/ImageIO.
// Input: tightly packed, upright, TOP-DOWN 8-bit luminance, already composited
// onto white, from the exact bounded raster used for geometry recognition.
// Output: actual recognized line corners, TL/TR/BR/BL, in that same source's
// top-left pixel-edge coordinate frame. No inferred text or room polygons.
// Apple API references:
// https://developer.apple.com/documentation/vision/recognizing-text-in-images
// https://developer.apple.com/documentation/vision/vndetectedobjectobservation/boundingbox
// https://developer.apple.com/documentation/vision/vnrequest/cancel()
// https://developer.apple.com/documentation/vision/vnrecognizedtext/boundingboxforrange:error:

static const int32_t OisTextMaxSide = 2048;
static const NSUInteger OisTextMaxLines = 1000;
static const NSUInteger OisTextMaxWords = 8000;
static const NSUInteger OisTextMaxLineCharacters = 2048;
static const NSUInteger OisTextMaxResultBytes = 1024 * 1024; // Includes terminating NUL.
static NSString *const OisTextTimeout = @"iOS plan text recognition timed out. Room names need manual review.";
static NSString *const OisTextLimit = @"The plan text exceeds the iOS recognition limit. Room names need manual review.";
static NSString *const OisTextFailure = @"iOS could not read the plan text. Room names need manual review.";

static double OisTextNow()
{
    return std::chrono::duration<double>(std::chrono::steady_clock::now().time_since_epoch()).count();
}

static NSData *OisTextPacket(int32_t width, int32_t height, NSArray *lines, NSString *error, BOOL canceled)
{
    NSDictionary *packet = @{@"Width": @(width), @"Height": @(height), @"Lines": lines ?: @[],
        @"Error": error ?: @"", @"Canceled": @(canceled)};
    NSData *data = [NSJSONSerialization dataWithJSONObject:packet options:0 error:NULL];
    if (data && data.length < OisTextMaxResultBytes) return data;
    // This fixed fallback is also valid JSON if encoding or the final size check fails.
    NSString *fallback = [NSString stringWithFormat:
        @"{\"Width\":%d,\"Height\":%d,\"Lines\":[],\"Error\":\"The plan text result could not be encoded within its limit. Room names need manual review.\",\"Canceled\":false}",
        (int)width, (int)height];
    return [fallback dataUsingEncoding:NSUTF8StringEncoding];
}

static NSArray *OisTextPoints(VNRectangleObservation *observation, int32_t width, int32_t height)
{
    CGPoint points[] = {observation.topLeft, observation.topRight,
        observation.bottomRight, observation.bottomLeft};
    NSMutableArray *result = [NSMutableArray arrayWithCapacity:4];
    for (CGPoint point : points) {
        // Tolerate only numerical roundoff at the image edges. Reject any real
        // out-of-frame/nonfinite observation instead of inventing coordinates.
        if (!std::isfinite(point.x) || !std::isfinite(point.y) ||
            point.x < -0.00001 || point.x > 1.00001 || point.y < -0.00001 || point.y > 1.00001)
            return nil;
        double x = std::max(0.0, std::min(1.0, (double)point.x));
        double y = std::max(0.0, std::min(1.0, (double)point.y));
        [result addObject:@{@"X": @(x * width), @"Y": @((1.0 - y) * height)}];
    }
    return result;
}

@interface OISPlanTextJob : NSObject
@property(nonatomic) int32_t jobId;
@property(nonatomic) int32_t width;
@property(nonatomic) int32_t height;
@property(nonatomic) double deadline;
// Access mutable state only under @synchronized(self). The worker and the
// provider retain independent references until performRequests has returned.
@property(nonatomic, strong) NSData *pixels;
@property(nonatomic, strong) VNRecognizeTextRequest *request;
@property(nonatomic, strong) NSData *result;
- (void)run;
- (void)expireIfNeeded;
- (void)cancel;
- (char *)copyResult;
@end

@implementation OISPlanTextJob

- (void)completeLines:(NSArray *)lines error:(NSString *)error
{
    [self expireIfNeeded];
    @synchronized (self) {
        if (!self.result)
            self.result = OisTextPacket(self.width, self.height, lines, error, NO);
    }
}

- (void)expireIfNeeded
{
    VNRecognizeTextRequest *request = nil;
    @synchronized (self) {
        if (!self.result && OisTextNow() >= self.deadline) {
            self.result = OisTextPacket(self.width, self.height, @[], OisTextTimeout, NO);
            request = self.request;
        }
    }
    // Never call framework cancellation while holding our state lock.
    [request cancel];
}

- (void)cancel
{
    VNRecognizeTextRequest *request = nil;
    @synchronized (self) {
        if (!self.result) {
            self.result = OisTextPacket(self.width, self.height, @[], @"", YES);
            request = self.request;
        }
    }
    [request cancel];
}

- (BOOL)isFinished
{
    [self expireIfNeeded];
    @synchronized (self) { return self.result != nil; }
}

- (char *)copyResult
{
    [self expireIfNeeded];
    NSData *data = nil;
    @synchronized (self) { data = self.result; }
    if (!data || data.length >= OisTextMaxResultBytes) return nullptr;
    char *copy = (char *)malloc(data.length + 1);
    if (!copy) return nullptr;
    memcpy(copy, data.bytes, data.length);
    copy[data.length] = '\0';
    return copy;
}

- (void)readObservations:(NSArray<VNRecognizedTextObservation *> *)observations
{
    if (observations.count > OisTextMaxLines) {
        [self completeLines:@[] error:OisTextLimit];
        return;
    }
    NSMutableArray *lines = [NSMutableArray arrayWithCapacity:observations.count];
    NSRegularExpression *tokens = [NSRegularExpression regularExpressionWithPattern:@"\\S+" options:0 error:NULL];
    if (!tokens) {
        [self completeLines:@[] error:OisTextFailure];
        return;
    }
    NSUInteger wordCount = 0;
    NSUInteger encodedBytes = 256; // Envelope plus separators; final packet is checked too.
    for (VNRecognizedTextObservation *observation in observations) {
        if ([self isFinished]) return;
        VNRecognizedText *candidate = [observation topCandidates:1].firstObject;
        NSString *text = candidate.string;
        if (text.length == 0) continue;
        if (text.length > OisTextMaxLineCharacters) {
            [self completeLines:@[] error:OisTextLimit];
            return;
        }
        NSArray *points = OisTextPoints(observation, self.width, self.height);
        if (!points) {
            [self completeLines:@[] error:@"iOS returned invalid plan text coordinates. Room names need manual review."];
            return;
        }
        // NSString and NSRegularExpression both use UTF-16 NSRange offsets.
        // Keep the candidate completely unchanged until all ranges have been
        // submitted to Vision; trimming/splitting first would shift those offsets.
        NSArray<NSTextCheckingResult *> *matches = [tokens matchesInString:text options:0
            range:NSMakeRange(0, text.length)];
        if (matches.count == 0) continue;
        if (matches.count > OisTextMaxWords - wordCount) {
            [self completeLines:@[] error:OisTextLimit];
            return;
        }
        NSMutableArray *words = [NSMutableArray arrayWithCapacity:matches.count];
        for (NSTextCheckingResult *match in matches) {
            if ([self isFinished]) return;
            NSError *wordError = nil;
            VNRectangleObservation *wordBox = [candidate boundingBoxForRange:match.range error:&wordError];
            NSArray *wordPoints = wordBox ? OisTextPoints(wordBox, self.width, self.height) : nil;
            if (wordError || !wordPoints) {
                [self completeLines:@[] error:@"iOS could not locate the plan text words. Room names need manual review."];
                return;
            }
            [words addObject:@{@"Text": [text substringWithRange:match.range], @"Points": wordPoints}];
        }
        wordCount += words.count;
        NSDictionary *line = @{@"Text": text, @"Points": points, @"Words": words};
        NSData *encodedLine = [NSJSONSerialization dataWithJSONObject:line options:0 error:NULL];
        if (!encodedLine || encodedLine.length >= OisTextMaxResultBytes - encodedBytes) {
            [self completeLines:@[] error:OisTextLimit];
            return;
        }
        encodedBytes += encodedLine.length + 1;
        [lines addObject:line];
    }
    [self completeLines:lines error:nil];
}

- (void)run
{
    CGColorSpaceRef color = nullptr;
    CGDataProviderRef provider = nullptr;
    CGImageRef image = nullptr;
    @try {
        if ([self isFinished]) return;
        if (@available(iOS 13.0, *)) {
            NSData *pixels = nil;
            VNRecognizeTextRequest *request = [[VNRecognizeTextRequest alloc] init];
            request.recognitionLevel = VNRequestTextRecognitionLevelAccurate;
            request.recognitionLanguages = @[@"en-US"];
            request.usesLanguageCorrection = NO;
            request.preferBackgroundProcessing = YES;
            @synchronized (self) {
                if (self.result) return;
                pixels = self.pixels;
                self.request = request;
            }
            color = CGColorSpaceCreateDeviceGray();
            provider = CGDataProviderCreateWithCFData((__bridge CFDataRef)pixels);
            if (color && provider)
                image = CGImageCreate((size_t)self.width, (size_t)self.height, 8, 8,
                    (size_t)self.width, color, (CGBitmapInfo)kCGImageAlphaNone,
                    provider, NULL, false, kCGRenderingIntentDefault);
            if (!image) {
                [self completeLines:@[] error:OisTextFailure];
                return;
            }
            // Direct CGImage creation preserves the supplied top-down scanlines;
            // there is no CGContext or UIKit draw operation that could flip them.
            VNImageRequestHandler *handler = [[VNImageRequestHandler alloc]
                initWithCGImage:image orientation:kCGImagePropertyOrientationUp options:@{}];
            if ([self isFinished]) return;
            NSError *error = nil;
            if (![handler performRequests:@[request] error:&error] || error) {
                [self completeLines:@[] error:OisTextFailure];
                return;
            }
            if (![self isFinished]) [self readObservations:request.results];
        } else {
            [self completeLines:@[] error:@"Apple Vision text recognition requires iOS 13 or later."];
        }
    } @catch (NSException *exception) {
        [self completeLines:@[] error:OisTextFailure];
    } @finally {
        if (image) CGImageRelease(image);
        if (provider) CGDataProviderRelease(provider);
        if (color) CGColorSpaceRelease(color);
        @synchronized (self) {
            self.request = nil;
            self.pixels = nil;
        }
    }
}

@end

// One externally retained handle and at most one actual worker, including a
// canceled/released Vision operation still unwinding. Repeated cancellation
// cannot create an unbounded queue of workers or pixel buffers.
static OISPlanTextJob *OisTextActiveJob;
static BOOL OisTextWorkerInFlight = NO;
static uint32_t OisTextNextId = 1; // Never recycle IDs into a late caller's handle.

extern "C" __attribute__((visibility("default"))) int32_t OisPlanTextAvailable(void)
{
    if (@available(iOS 13.0, *)) return 1;
    return 0;
}

// Returns a generated positive job ID, or 0 for invalid input/unavailable/busy.
// The byte copy completes before return; the managed pin can then be released.
extern "C" __attribute__((visibility("default"))) int32_t OisPlanTextStart(
    const uint8_t *topDownLuminance, int32_t byteCount, int32_t width, int32_t height, int32_t timeoutMs)
{
    @autoreleasepool {
        if (!OisPlanTextAvailable() || !topDownLuminance || width < 1 || height < 1 ||
            width > OisTextMaxSide || height > OisTextMaxSide ||
            byteCount != (int64_t)width * height || timeoutMs < 100 || timeoutMs > 30000)
            return 0;
        @synchronized ([OISPlanTextJob class]) {
            if (OisTextActiveJob || OisTextWorkerInFlight ||
                OisTextNextId > (uint32_t)std::numeric_limits<int32_t>::max()) return 0;
            OISPlanTextJob *job = [[OISPlanTextJob alloc] init];
            job.jobId = (int32_t)OisTextNextId++;
            job.width = width;
            job.height = height;
            job.deadline = OisTextNow() + timeoutMs / 1000.0;
            job.pixels = [NSData dataWithBytes:topDownLuminance length:(NSUInteger)byteCount];
            if (!job.pixels) return 0;
            OisTextActiveJob = job;
            OisTextWorkerInFlight = YES;
            dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
                @autoreleasepool {
                    @try { [job run]; }
                    @finally {
                        @synchronized ([OISPlanTextJob class]) { OisTextWorkerInFlight = NO; }
                    }
                }
            });
            // The delayed watchdog retains no job or pixel data after completion.
            // Poll checks the same monotonic deadline in case this queue is delayed.
            __weak OISPlanTextJob *weakJob = job;
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)timeoutMs * NSEC_PER_MSEC),
                dispatch_get_global_queue(QOS_CLASS_UTILITY, 0), ^{
                    @autoreleasepool { [weakJob expireIfNeeded]; }
                });
            return job.jobId;
        }
    }
}

static OISPlanTextJob *OisTextFindJob(int32_t jobId)
{
    @synchronized ([OISPlanTextJob class]) {
        return jobId > 0 && OisTextActiveJob.jobId == jobId ? OisTextActiveJob : nil;
    }
}

// nullptr means pending or an unknown/released handle. Completion is an immutable
// snapshot: each non-null poll is a distinct malloc allocation, not consumed state.
extern "C" __attribute__((visibility("default"))) char *OisPlanTextPoll(int32_t jobId)
{
    @autoreleasepool { return [OisTextFindJob(jobId) copyResult]; }
}

extern "C" __attribute__((visibility("default"))) void OisPlanTextCancel(int32_t jobId)
{
    @autoreleasepool { [OisTextFindJob(jobId) cancel]; }
}

// Always call in managed finally, even after cancellation/timeout. The worker's
// own strong reference keeps input alive until Vision has actually returned.
extern "C" __attribute__((visibility("default"))) void OisPlanTextRelease(int32_t jobId)
{
    @autoreleasepool {
        OISPlanTextJob *job = nil;
        @synchronized ([OISPlanTextJob class]) {
            if (jobId > 0 && OisTextActiveJob.jobId == jobId) {
                job = OisTextActiveJob;
                OisTextActiveJob = nil;
            }
        }
        [job cancel];
    }
}

extern "C" __attribute__((visibility("default"))) void OisPlanTextFreeString(char *value)
{
    free(value);
}
