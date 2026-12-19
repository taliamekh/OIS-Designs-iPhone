#import <UIKit/UIKit.h>
#import <Availability.h>
#include <cmath>
#include <cstdint>

// Exported by Unity's iOS trampoline. This is the UIView whose layer renders the room.
extern "C" UIView *UnityGetGLView(void);

struct OisViewportMetrics {
    float width, height;
    float left, bottom, right, top;
    float keyboardBottom, controlHeight;
};

@interface OisNativeButton : UIButton
@property(nonatomic, copy) NSString *oisTitle;
@property(nonatomic, copy) NSString *oisSymbol;
@property(nonatomic, copy) UIContentSizeCategory oisContentSize;
@property(nonatomic) BOOL oisPrimary;
@property(nonatomic) BOOL oisIconOnly;
@property(nonatomic) BOOL oisJoystick;
@property(nonatomic) BOOL oisStickHeld;
@property(nonatomic) BOOL oisDragging;
@property(nonatomic) CGPoint oisOrigin;
@property(nonatomic) CGPoint oisDirection;
@property(nonatomic, strong) UIView *oisThumb;
@property(nonatomic, copy) NSArray<NSDictionary *> *oisMenu;
- (void)resetJoystick;
@end

@implementation OisNativeButton
// A disabled button still occupies its UI slot. Keep the touches inside it from
// bubbling into the Unity renderer and potentially deselecting the room.
- (void)touchesBegan:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    if (!self.enabled) return;
    if (!self.oisJoystick) { [super touchesBegan:touches withEvent:event]; return; }
    self.oisOrigin = [touches.anyObject locationInView:self];
    self.oisDragging = NO;
    [self resetJoystick];
    self.oisStickHeld = YES;
}

- (void)touchesMoved:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    if (!self.enabled) return;
    if (!self.oisJoystick) { [super touchesMoved:touches withEvent:event]; return; }
    CGPoint position = [touches.anyObject locationInView:self];
    CGFloat dx = position.x - self.oisOrigin.x, dy = position.y - self.oisOrigin.y;
    CGFloat distance = std::hypot(dx, dy);
    if (!self.oisDragging && distance < 6.0) return;
    self.oisDragging = YES;
    CGFloat divisor = MAX(22.0, distance);
    self.oisDirection = CGPointMake(dx / divisor, -dy / divisor);
    self.oisThumb.transform = CGAffineTransformMakeTranslation(dx / divisor * 16.0, dy / divisor * 16.0);
}

- (void)touchesEnded:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    if (!self.enabled) return;
    if (!self.oisJoystick) { [super touchesEnded:touches withEvent:event]; return; }
    CGPoint position = [touches.anyObject locationInView:self];
    BOOL tapped = !self.oisDragging && CGRectContainsPoint(self.bounds, position);
    [self resetJoystick];
    if (tapped) [self sendActionsForControlEvents:UIControlEventPrimaryActionTriggered];
}

- (void)touchesCancelled:(NSSet<UITouch *> *)touches withEvent:(UIEvent *)event
{
    if (self.oisJoystick) [self resetJoystick];
    else if (self.enabled) [super touchesCancelled:touches withEvent:event];
}

- (void)resetJoystick
{
    self.oisStickHeld = NO;
    self.oisDirection = CGPointZero;
    self.oisThumb.transform = CGAffineTransformIdentity;
}
@end

@interface OisNativeOverlay : UIView
@property(nonatomic, strong) NSMutableDictionary<NSNumber *, OisNativeButton *> *buttons;
@property(nonatomic, strong) NSMutableArray<NSNumber *> *presses;
@property(nonatomic, copy) UIContentSizeCategory contentSize;
@property(nonatomic) CGRect presentedBounds;
- (void)press:(OisNativeButton *)button;
@end

@implementation OisNativeOverlay
- (UIView *)hitTest:(CGPoint)point withEvent:(UIEvent *)event
{
    if (self.hidden || !self.userInteractionEnabled || self.alpha <= 0.01 ||
        ![self pointInside:point withEvent:event]) return nil;
    for (OisNativeButton *button in self.subviews.reverseObjectEnumerator) {
        CGPoint local = [button convertPoint:point fromView:self];
        if (!button.hidden && button.alpha > 0.01 && CGRectContainsPoint(button.bounds, local)) {
            if (!button.enabled) return button;
            return [button hitTest:local withEvent:event] ?: button;
        }
    }
    // UIKit continues the hit test in the Unity render view under this container.
    return nil;
}

- (void)press:(OisNativeButton *)button
{
    if (button.enabled && self.presses.count < 32)
        [self.presses addObject:@(button.tag)];
}
@end

static OisNativeOverlay *gOverlay;

static void OisConfigureMenu(OisNativeButton *button, NSArray<NSDictionary *> *items)
{
    if (!items.count) return;
    if ([button.oisMenu isEqualToArray:items]) return;
    __weak OisNativeOverlay *overlay = gOverlay;
    NSMutableArray<UIAction *> *actions = [NSMutableArray arrayWithCapacity:items.count];
    for (NSDictionary *item in items) {
        NSNumber *identifier = item[@"id"];
        UIAction *action = [UIAction actionWithTitle:item[@"title"]
            image:[UIImage systemImageNamed:item[@"symbol"]] identifier:nil handler:^(__unused UIAction *sender) {
                if (overlay && overlay.presses.count < 32) [overlay.presses addObject:identifier];
        }];
        if (![item[@"enabled"] boolValue]) action.attributes = UIMenuElementAttributesDisabled;
        if ([item[@"selected"] boolValue]) action.state = UIMenuElementStateOn;
        [actions addObject:action];
    }
    button.oisMenu = items;
    button.menu = [UIMenu menuWithChildren:actions];
    button.showsMenuAsPrimaryAction = YES;
}

static void OisConfigureJoystick(OisNativeButton *button)
{
    if (!button.oisJoystick || button.oisThumb) return;
    UIView *thumb = [[UIView alloc] initWithFrame:CGRectZero];
    thumb.backgroundColor = [UIColor colorWithWhite:0.1 alpha:1];
    thumb.bounds = CGRectMake(0, 0, 32, 32);
    thumb.center = CGPointMake(CGRectGetMidX(button.bounds), CGRectGetMidY(button.bounds));
    thumb.layer.cornerRadius = 16;
    thumb.clipsToBounds = YES;
    thumb.userInteractionEnabled = NO;
    [button addSubview:thumb];
    button.oisThumb = thumb;
}

static UIView *OisVisibleUnityView()
{
    // Unity's display-link player loop and UIKit actions run on the main thread.
    if (!NSThread.isMainThread) return nil;
    UIView *view = UnityGetGLView();
    return view.window != nil && !view.hidden && CGRectGetWidth(view.bounds) > 0 &&
        CGRectGetHeight(view.bounds) > 0 ? view : nil;
}

static void OisDetachOverlay()
{
    [gOverlay removeFromSuperview];
    gOverlay = nil;
}

static UIFont *OisButtonFont(UITraitCollection *traits)
{
    return [UIFont preferredFontForTextStyle:UIFontTextStyleSubheadline compatibleWithTraitCollection:traits];
}

static CGFloat OisHeight(UITraitCollection *traits)
{
    return MAX(44.0, std::ceil(OisButtonFont(traits).lineHeight) + 16.0);
}

extern "C" __attribute__((visibility("default"))) int32_t OisGetMobileViewport(OisViewportMetrics *metrics)
{
    UIView *view = OisVisibleUnityView();
    if (!view || !metrics) return 0;
    CGRect bounds = view.bounds;
    CGRect safe = view.safeAreaLayoutGuide.layoutFrame;
    if (CGRectIsEmpty(safe)) return 0;

    CGFloat bottom = MAX(0.0, CGRectGetMaxY(bounds) - CGRectGetMaxY(safe));
    // A hidden or undocked keyboard leaves the guide at the bottom safe inset. Only
    // report actual occlusion to Unity, which already measures that inset separately.
    CGRect keyboard = view.keyboardLayoutGuide.layoutFrame;
    CGFloat keyboardBottom = CGRectIsEmpty(keyboard) ? 0 : CGRectGetMaxY(bounds) - CGRectGetMinY(keyboard);
    keyboardBottom = keyboardBottom > bottom + 0.5 ? MIN(CGRectGetHeight(bounds), keyboardBottom) : 0;

    metrics->width = CGRectGetWidth(bounds);
    metrics->height = CGRectGetHeight(bounds);
    metrics->left = MAX(0.0, CGRectGetMinX(safe) - CGRectGetMinX(bounds));
    metrics->bottom = bottom;
    metrics->right = MAX(0.0, CGRectGetMaxX(bounds) - CGRectGetMaxX(safe));
    metrics->top = MAX(0.0, CGRectGetMinY(safe) - CGRectGetMinY(bounds));
    metrics->keyboardBottom = keyboardBottom;
    metrics->controlHeight = OisHeight(view.traitCollection);
    return 1;
}

static void OisConfigureButton(OisNativeButton *button, NSDictionary *item, CGRect frame)
{
    NSString *title = item[@"title"];
    NSString *symbol = item[@"symbol"];
    BOOL selected = [item[@"selected"] boolValue];
    BOOL primary = [item[@"primary"] boolValue];
    BOOL iconOnly = [item[@"iconOnly"] boolValue];
    BOOL enabled = [item[@"enabled"] boolValue];
    BOOL joystick = [item[@"joystick"] boolValue];
    button.oisJoystick = joystick;
    UIContentSizeCategory category = button.traitCollection.preferredContentSizeCategory;
    BOOL changed = ![button.oisTitle isEqualToString:title] || ![button.oisSymbol isEqualToString:symbol] ||
        ![button.oisContentSize isEqualToString:category] || button.selected != selected ||
        button.oisPrimary != primary || button.oisIconOnly != iconOnly ||
        !CGSizeEqualToSize(button.frame.size, frame.size);
    if (!CGRectEqualToRect(button.frame, frame)) button.frame = frame;
    if (button.enabled != enabled) button.enabled = enabled;

    if (changed) {
        BOOL prominent = primary || selected;
        UIButtonConfiguration *config = UIButtonConfiguration.filledButtonConfiguration;
        UIColor *ink = [UIColor colorWithWhite:0.1 alpha:1];
        config.baseBackgroundColor = prominent ? ink : [UIColor colorWithWhite:0.96 alpha:1];
        config.baseForegroundColor = prominent ? UIColor.whiteColor : ink;
        config.background.strokeColor = prominent ? ink : [UIColor colorWithWhite:0.87 alpha:1];
        config.background.strokeWidth = 1;
        config.cornerStyle = UIButtonConfigurationCornerStyleCapsule;
        config.contentInsets = NSDirectionalEdgeInsetsMake(5.0, 8.0, 5.0, 8.0);
        config.imagePadding = 4.0;
        config.titleLineBreakMode = NSLineBreakByTruncatingTail;

        UIFont *font = OisButtonFont(button.traitCollection);
        UIImage *image = symbol.length ? [UIImage systemImageNamed:symbol] : nil;
        CGFloat symbolSize = MIN(font.pointSize, CGRectGetWidth(frame) - 16.0);
        if (image && symbolSize > 0) {
            config.image = image;
            config.preferredSymbolConfigurationForImage =
                [UIImageSymbolConfiguration configurationWithPointSize:symbolSize];
        }
        NSDictionary *attrs = @{ NSFontAttributeName : font };
        CGFloat available = CGRectGetWidth(frame) - 16.0;
        CGFloat titleWidth = std::ceil([title sizeWithAttributes:attrs].width);
        CGFloat withSymbolWidth = config.image ? titleWidth + symbolSize + config.imagePadding : titleWidth;
        if (!joystick && (!config.image || (!iconOnly && withSymbolWidth <= available))) {
            // The pill can grow with Dynamic Type until adjacent targets need the space.
            if (!config.image && titleWidth > available && available > 0.0) {
                UIFont *fitted = [UIFont fontWithDescriptor:font.fontDescriptor size:floor(font.pointSize * available / titleWidth)];
                attrs = @{ NSFontAttributeName : fitted };
            }
            config.attributedTitle = [[NSAttributedString alloc] initWithString:title attributes:attrs];
        }

        button.selected = selected;
        button.configuration = config;
        button.oisTitle = title;
        button.oisSymbol = symbol;
        button.oisContentSize = category;
        button.oisPrimary = primary;
        button.oisIconOnly = iconOnly;
        button.accessibilityLabel = title;
    }
    OisConfigureJoystick(button);
    if ([item[@"menu"] isKindOfClass:NSArray.class]) OisConfigureMenu(button, item[@"menu"]);
    button.accessibilityTraits = UIAccessibilityTraitButton | (selected ? UIAccessibilityTraitSelected : 0) |
        (enabled ? 0 : UIAccessibilityTraitNotEnabled);
}

extern "C" __attribute__((visibility("default"))) int32_t OisNativeOverlayReady()
{
    UIView *view = OisVisibleUnityView();
    return view && gOverlay && gOverlay.superview == view &&
        CGRectEqualToRect(gOverlay.presentedBounds, view.bounds) &&
        [gOverlay.contentSize isEqualToString:view.traitCollection.preferredContentSizeCategory];
}

extern "C" __attribute__((visibility("default"))) int32_t OisPresentMobileButtons(
    const uint8_t *json, int32_t length, float safeX, float safeY, float windowWidth, float windowHeight)
{
    UIView *view = OisVisibleUnityView();
    if (!view || !json || length <= 0 || !std::isfinite(safeX) || !std::isfinite(safeY) ||
        !std::isfinite(windowWidth) || !std::isfinite(windowHeight) || windowWidth <= 0 || windowHeight <= 0)
        return 0;

    CGRect bounds = view.bounds;
    const CGFloat scaleX = CGRectGetWidth(bounds) / windowWidth;
    const CGFloat scaleY = CGRectGetHeight(bounds) / windowHeight;
    // During rotation the renderer and UIKit can briefly disagree on the bounds.
    if (std::fabs(scaleX / scaleY - 1.0) > 0.025) return 0;

    NSData *data = [NSData dataWithBytesNoCopy:(void *)json length:(NSUInteger)length freeWhenDone:NO];
    id packet = [NSJSONSerialization JSONObjectWithData:data options:0 error:nullptr];
    if (![packet isKindOfClass:NSDictionary.class]) return 0;
    NSArray<NSDictionary *> *items = packet[@"buttons"];
    if (![items isKindOfClass:NSArray.class] || items.count == 0) return 0;

    NSMutableDictionary<NSNumber *, NSValue *> *frames = [NSMutableDictionary dictionaryWithCapacity:items.count];
    for (NSDictionary *item in items) {
        NSNumber *identifier = item[@"id"];
        CGRect frame = CGRectMake((safeX + [item[@"x"] doubleValue]) * scaleX,
                                  (safeY + [item[@"y"] doubleValue]) * scaleY,
                                  [item[@"width"] doubleValue] * scaleX,
                                  [item[@"height"] doubleValue] * scaleY);
        if (!identifier || frames[identifier] || !std::isfinite(CGRectGetMinX(frame)) ||
            !std::isfinite(CGRectGetMinY(frame)) || !std::isfinite(CGRectGetWidth(frame)) ||
            !std::isfinite(CGRectGetHeight(frame)) || CGRectIsEmpty(frame) ||
            !CGRectContainsRect(CGRectInset(CGRectMake(0, 0, bounds.size.width, bounds.size.height), -1.0, -1.0), frame))
            return 0;
        frames[identifier] = [NSValue valueWithCGRect:frame];
    }

    if (!gOverlay || gOverlay.superview != view) {
        OisDetachOverlay();
        gOverlay = [[OisNativeOverlay alloc] initWithFrame:bounds];
        gOverlay.backgroundColor = UIColor.clearColor;
        gOverlay.opaque = NO;
        gOverlay.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
        gOverlay.overrideUserInterfaceStyle = UIUserInterfaceStyleLight;
        gOverlay.isAccessibilityElement = NO;
        gOverlay.buttons = [NSMutableDictionary new];
        gOverlay.presses = [NSMutableArray new];
        [view addSubview:gOverlay];
    }
    gOverlay.frame = bounds;
    gOverlay.presentedBounds = bounds;
    gOverlay.contentSize = view.traitCollection.preferredContentSizeCategory;
    for (NSNumber *identifier in gOverlay.buttons.allKeys) {
        if (!frames[identifier]) {
            [gOverlay.buttons[identifier] removeFromSuperview];
            [gOverlay.buttons removeObjectForKey:identifier];
        }
    }
    NSMutableArray<OisNativeButton *> *accessibilityOrder = [NSMutableArray arrayWithCapacity:items.count];
    for (NSDictionary *item in items) {
        NSNumber *identifier = item[@"id"];
        OisNativeButton *button = gOverlay.buttons[identifier];
        if (!button) {
            button = [OisNativeButton buttonWithType:UIButtonTypeSystem];
            button.tag = identifier.intValue;
            button.isAccessibilityElement = YES;
            button.accessibilityIdentifier = [@"ois.button." stringByAppendingString:identifier.stringValue];
            [button addTarget:gOverlay action:@selector(press:) forControlEvents:UIControlEventPrimaryActionTriggered];
            gOverlay.buttons[identifier] = button;
            [gOverlay addSubview:button];
        }
        OisConfigureButton(button, item, frames[identifier].CGRectValue);
        [gOverlay bringSubviewToFront:button];
        [accessibilityOrder addObject:button];
    }
    gOverlay.accessibilityElements = accessibilityOrder;
    return 1;
}

extern "C" __attribute__((visibility("default"))) void OisClearMobileButtons()
{
    if (NSThread.isMainThread) OisDetachOverlay();
}

extern "C" __attribute__((visibility("default"))) int32_t OisDequeueMobilePress(int32_t *result)
{
    if (!NSThread.isMainThread || !result) return 0;
    while (gOverlay.presses.count) {
        NSNumber *identifier = gOverlay.presses.firstObject;
        [gOverlay.presses removeObjectAtIndex:0];
        *result = identifier.intValue;
        return 1;
    }
    return 0;
}

extern "C" __attribute__((visibility("default"))) int32_t OisGetJoystick(float *x, float *y)
{
    if (!NSThread.isMainThread || !x || !y) return 0;
    for (OisNativeButton *button in gOverlay.buttons.allValues) {
        if (!button.oisJoystick || !button.enabled) continue;
        *x = button.oisDirection.x;
        *y = button.oisDirection.y;
        // Distinguish a held, centred stick from an idle one for Unity's look gesture.
        return button.oisStickHeld ? 2 : 1;
    }
    return 0;
}

extern "C" __attribute__((visibility("default"))) int32_t OisShareRoomImage(const char *imagePath)
{
    UIView *view = OisVisibleUnityView();
    if (!view || !imagePath) return 0;
    NSString *path = [NSString stringWithUTF8String:imagePath];
    if (!path.length) return 0;
    UIViewController *presenter = view.window.rootViewController;
    if (!presenter) return 0;
    NSURL *file = [NSURL fileURLWithPath:path];
    dispatch_async(dispatch_get_main_queue(), ^{
        UIViewController *host = presenter;
        while (host.presentedViewController && !host.presentedViewController.isBeingDismissed)
            host = host.presentedViewController;
        UIActivityViewController *sheet = [[UIActivityViewController alloc] initWithActivityItems:@[file]
                                                                          applicationActivities:nil];
        sheet.popoverPresentationController.sourceView = view;
        sheet.popoverPresentationController.sourceRect = CGRectMake(CGRectGetMaxX(view.bounds) - 35,
            CGRectGetMinY(view.safeAreaLayoutGuide.layoutFrame) + 30, 1, 1);
        [host presentViewController:sheet animated:YES completion:nil];
    });
    return 1;
}
