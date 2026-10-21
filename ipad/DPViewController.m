#import "DPViewController.h"

static NSString *const kHostKey = @"deckpanel.host";

@interface DPViewController ()
@property (strong, nonatomic) UIWebView *web;
@property (strong, nonatomic) UILabel *status;
@property (assign, nonatomic) BOOL asking;
@property (assign, nonatomic) BOOL loadedOnce;
@end

@implementation DPViewController

- (BOOL)prefersStatusBarHidden { return YES; }
- (UIStatusBarStyle)preferredStatusBarStyle { return UIStatusBarStyleLightContent; }
- (BOOL)shouldAutorotate { return YES; }
- (UIInterfaceOrientationMask)supportedInterfaceOrientations { return UIInterfaceOrientationMaskAll; }

- (void)viewDidLoad {
	[super viewDidLoad];
	self.view.backgroundColor = [UIColor blackColor];

	self.web = [[UIWebView alloc] initWithFrame:self.view.bounds];
	self.web.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
	self.web.delegate = self;
	self.web.backgroundColor = [UIColor blackColor];
	self.web.opaque = NO;
	self.web.scrollView.bounces = NO;
	self.web.scrollView.scrollEnabled = NO;
	self.web.scalesPageToFit = NO;
	self.web.allowsInlineMediaPlayback = YES;
	[self.view addSubview:self.web];

	self.status = [[UILabel alloc] initWithFrame:CGRectMake(0, 0, 600, 80)];
	self.status.textColor = [UIColor colorWithWhite:0.6 alpha:1];
	self.status.textAlignment = NSTextAlignmentCenter;
	self.status.numberOfLines = 2;
	self.status.font = [UIFont systemFontOfSize:18];
	self.status.autoresizingMask = UIViewAutoresizingFlexibleLeftMargin | UIViewAutoresizingFlexibleRightMargin | UIViewAutoresizingFlexibleTopMargin | UIViewAutoresizingFlexibleBottomMargin;
	self.status.hidden = YES;
	[self.view addSubview:self.status];

	// Сменить адрес ПК: два пальца, удержание две секунды
	UILongPressGestureRecognizer *press = [[UILongPressGestureRecognizer alloc] initWithTarget:self action:@selector(changeHost:)];
	press.numberOfTouchesRequired = 2;
	press.minimumPressDuration = 2.0;
	press.cancelsTouchesInView = NO;
	[self.view addGestureRecognizer:press];
}

- (void)viewDidAppear:(BOOL)animated {
	[super viewDidAppear:animated];
	[self start];
}

- (void)viewDidLayoutSubviews {
	[super viewDidLayoutSubviews];
	self.status.center = CGPointMake(CGRectGetMidX(self.view.bounds), CGRectGetMidY(self.view.bounds));
}

- (NSString *)savedHost {
	NSString *host = [[NSUserDefaults standardUserDefaults] stringForKey:kHostKey];
	return host.length ? host : nil;
}

- (void)start {
	if (self.asking) return;
	NSString *host = [self savedHost];
	if (!host) { [self askHostWithMessage:@"Введите адрес ПК с DeckPanel, например 192.168.1.5:4780 (он показан в окне 📱 на компьютере)."]; return; }
	[self loadHost:host];
}

- (void)loadHost:(NSString *)host {
	NSString *urlString = [NSString stringWithFormat:@"http://%@/lite.html", host];
	NSURL *url = [NSURL URLWithString:urlString];
	if (!url) { [self askHostWithMessage:@"Адрес не распознан. Введите его ещё раз."]; return; }
	[self.web loadRequest:[NSURLRequest requestWithURL:url cachePolicy:NSURLRequestReloadIgnoringLocalCacheData timeoutInterval:10]];
}

- (void)askHostWithMessage:(NSString *)message {
	if (self.asking) return;
	self.asking = YES;
	UIAlertController *alert = [UIAlertController alertControllerWithTitle:@"Адрес ПК" message:message preferredStyle:UIAlertControllerStyleAlert];
	[alert addTextFieldWithConfigurationHandler:^(UITextField *field) {
		field.placeholder = @"192.168.1.5:4780";
		field.text = [self savedHost];
		field.keyboardType = UIKeyboardTypeURL;
		field.autocapitalizationType = UITextAutocapitalizationTypeNone;
		field.autocorrectionType = UITextAutocorrectionTypeNo;
	}];
	[alert addAction:[UIAlertAction actionWithTitle:@"Подключить" style:UIAlertActionStyleDefault handler:^(UIAlertAction *action) {
		NSString *text = [alert.textFields.firstObject.text stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
		NSString *input = [text rangeOfString:@"://"].location == NSNotFound ? [@"http://" stringByAppendingString:text] : text;
		NSURLComponents *parts = [NSURLComponents componentsWithString:input];
		if (![parts.scheme.lowercaseString isEqualToString:@"http"] || !parts.host.length || parts.user || parts.password || (parts.port && (parts.port.integerValue < 1 || parts.port.integerValue > 65535))) {
			self.asking = NO;
			[self askHostWithMessage:@"Введите HTTP-адрес ПК, например 192.168.1.5:4780."];
			return;
		}
		NSString *hostname = parts.host;
		if ([hostname rangeOfString:@":"].location != NSNotFound && ![hostname hasPrefix:@"["]) hostname = [NSString stringWithFormat:@"[%@]", hostname];
		text = [NSString stringWithFormat:@"%@:%@", hostname, parts.port ?: @4780];
		self.asking = NO;
		if (text.length) {
			[[NSUserDefaults standardUserDefaults] setObject:text forKey:kHostKey];
			[[NSUserDefaults standardUserDefaults] synchronize];
		}
		[self start];
	}]];
	if ([self savedHost]) {
		[alert addAction:[UIAlertAction actionWithTitle:@"Отмена" style:UIAlertActionStyleCancel handler:^(UIAlertAction *action) { self.asking = NO; }]];
	}
	[self presentViewController:alert animated:YES completion:nil];
}

- (void)changeHost:(UILongPressGestureRecognizer *)gesture {
	if (gesture.state != UIGestureRecognizerStateBegan) return;
	[self askHostWithMessage:@"Новый адрес ПК с DeckPanel."];
}

#pragma mark - UIWebViewDelegate

- (void)webViewDidFinishLoad:(UIWebView *)webView {
	self.loadedOnce = YES;
	self.status.hidden = YES;
}

- (void)webView:(UIWebView *)webView didFailLoadWithError:(NSError *)error {
	if (error.code == NSURLErrorCancelled) return;
	self.status.text = [NSString stringWithFormat:@"Нет связи с %@\nПовтор через несколько секунд. Сменить адрес: два пальца, удержание.", [self savedHost] ?: @"ПК"];
	self.status.hidden = NO;
	[NSObject cancelPreviousPerformRequestsWithTarget:self selector:@selector(start) object:nil];
	[self performSelector:@selector(start) withObject:nil afterDelay:5.0];
}

@end
