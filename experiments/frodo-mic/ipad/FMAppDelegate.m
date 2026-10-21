#import "FMAppDelegate.h"
#import "FMViewController.h"
@implementation FMAppDelegate
- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)options {
    self.window = [[UIWindow alloc] initWithFrame:[UIScreen mainScreen].bounds];
    self.window.rootViewController = [FMViewController new];
    [self.window makeKeyAndVisible];
    return YES;
}
@end
