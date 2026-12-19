#import <UIKit/UIKit.h>
#import <Foundation/Foundation.h>
#include <stdint.h>

extern "C" UIViewController *UnityGetGLViewController(void);
extern "C" void UnitySendMessage(const char *, const char *, const char *);

// Dynamic lookup keeps non-scanning Unity exports buildable before the local Swift
// package is linked. A missing package is reported, never accepted as a scan.
@protocol OISScanFactory
+ (UIViewController *)makeControllerWithResult:(void (^)(NSString *))result
                                        error:(void (^)(NSString *))error;
+ (void)stopController:(UIViewController *)controller;
+ (BOOL)isSupported;
@end

#if OIS_LINK_SCANNER
// Keep a direct ObjC reference so the linker cannot discard the Swift dylib.
@interface OISScanHostFactory : NSObject <OISScanFactory>
@end
#endif

static UIViewController *oisScanController;
static NSString *oisScanReceiver;
static uint64_t oisScanGeneration;

static Class<OISScanFactory> OISFactory(void) {
#if OIS_LINK_SCANNER
    return [OISScanHostFactory class];
#else
    Class<OISScanFactory> factory = (Class<OISScanFactory>)NSClassFromString(@"OISScanHostFactory");
    if (!factory) {
        NSString *path = [NSBundle.mainBundle.privateFrameworksPath stringByAppendingPathComponent:@"OISRoomScanner.framework"];
        if (path) [[NSBundle bundleWithPath:path] load];
        factory = (Class<OISScanFactory>)NSClassFromString(@"OISScanHostFactory");
    }
    return factory;
#endif
}

static void OISStop(void) {
    UIViewController *controller = oisScanController;
    oisScanController = nil;
    oisScanReceiver = nil;
    ++oisScanGeneration;
    if (controller) {
        [OISFactory() stopController:controller];
        [controller dismissViewControllerAnimated:YES completion:nil];
    }
}

extern "C" __attribute__((visibility("default"))) int OISScanIsSupported(void) {
    Class<OISScanFactory> factory = OISFactory();
    return factory && [factory isSupported] ? 1 : 0;
}

extern "C" __attribute__((visibility("default"))) void OISScanPresent(const char *gameObjectName) {
    NSString *receiver = gameObjectName ? [NSString stringWithUTF8String:gameObjectName] : nil;
    if (!receiver.length || receiver.length > 128) return;
    dispatch_async(dispatch_get_main_queue(), ^{
        if (oisScanController) {
            UnitySendMessage(receiver.UTF8String, "OnOISScanError", "A capture is already active.");
            return;
        }
        Class<OISScanFactory> factory = OISFactory();
        if (!factory || ![factory isSupported]) {
            UnitySendMessage(receiver.UTF8String, "OnOISScanError",
                             "Native capture is unavailable. Link the local OISRoomScanner package in Xcode.");
            return;
        }
        UIViewController *presenter = UnityGetGLViewController();
        if (!presenter || presenter.presentedViewController) {
            UnitySendMessage(receiver.UTF8String, "OnOISScanError", "Close the current panel before starting Scan.");
            return;
        }
        const uint64_t request = ++oisScanGeneration;
        oisScanReceiver = [receiver copy];
        UIViewController *controller = [factory makeControllerWithResult:^(NSString *json) {
            dispatch_async(dispatch_get_main_queue(), ^{
                if (request != oisScanGeneration || !oisScanController) return;
                NSString *target = oisScanReceiver;
                OISStop();
                UnitySendMessage(target.UTF8String, "OnOISScanResult", json.UTF8String);
            });
        } error:^(NSString *message) {
            dispatch_async(dispatch_get_main_queue(), ^{
                if (request != oisScanGeneration || !oisScanController) return;
                NSString *target = oisScanReceiver;
                OISStop();
                UnitySendMessage(target.UTF8String, "OnOISScanError", message.UTF8String);
            });
        }];
        if (!controller) {
            oisScanReceiver = nil;
            UnitySendMessage(receiver.UTF8String, "OnOISScanError", "Capture could not be presented.");
            return;
        }
        oisScanController = controller;
        [presenter presentViewController:controller animated:YES completion:nil];
    });
}

extern "C" __attribute__((visibility("default"))) void OISScanCancel(void) {
    dispatch_async(dispatch_get_main_queue(), ^{ OISStop(); });
}
