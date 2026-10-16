#import "DPAppDelegate.h"
#import "DPViewController.h"

@implementation DPAppDelegate

- (BOOL)application:(UIApplication *)application didFinishLaunchingWithOptions:(NSDictionary *)launchOptions {
	// Пульт на подставке: экран не гаснет, пока приложение открыто
	application.idleTimerDisabled = YES;

	self.window = [[UIWindow alloc] initWithFrame:[UIScreen mainScreen].bounds];
	self.window.backgroundColor = [UIColor blackColor];
	self.window.rootViewController = [[DPViewController alloc] init];
	[self.window makeKeyAndVisible];
	return YES;
}

- (void)applicationDidBecomeActive:(UIApplication *)application {
	application.idleTimerDisabled = YES;
}

@end
