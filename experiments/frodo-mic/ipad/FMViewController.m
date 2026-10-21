#import "FMViewController.h"
#import <AVFoundation/AVFoundation.h>
#import <AudioToolbox/AudioToolbox.h>
#import <QuartzCore/QuartzCore.h>
#include <math.h>

static NSDictionary *FMObject(NSData *data) {
    id value = data ? [NSJSONSerialization JSONObjectWithData:data options:0 error:NULL] : nil;
    return [value isKindOfClass:[NSDictionary class]] ? value : nil;
}

@interface FMViewController () <AVAudioRecorderDelegate, AVAudioPlayerDelegate, NSURLSessionTaskDelegate>
@property (strong, nonatomic) UIScrollView *scroll;
@property (strong, nonatomic) UIView *card;
@property (strong, nonatomic) UILabel *heading, *intro, *address, *status, *clock, *hint;
@property (strong, nonatomic) UIButton *connectButton, *recordButton, *playButton, *sendButton;
@property (strong, nonatomic) UIProgressView *meter;
@property (strong, nonatomic) AVAudioRecorder *recorder;
@property (strong, nonatomic) AVAudioPlayer *player;
@property (strong, nonatomic) NSTimer *meterTimer;
@property (strong, nonatomic) NSURLSession *network;
@property (strong, nonatomic) NSURLSessionTask *task;
@property (strong, nonatomic) NSURL *waveURL;
@property (strong, nonatomic) NSString *host, *token;
@property (assign, nonatomic) BOOL recording, uploading, connecting, permissionPending, sendOnFinish, hasClip;
@property (assign, nonatomic) NSUInteger operation;
@end

@implementation FMViewController

- (UIColor *)accent { return [UIColor colorWithRed:.80 green:.62 blue:.96 alpha:1]; }
- (UILabel *)label:(CGFloat)size {
    UILabel *label = [UILabel new]; label.textColor = [UIColor colorWithWhite:.92 alpha:1];
    label.font = [UIFont systemFontOfSize:size]; label.numberOfLines = 0;
    [self.card addSubview:label]; return label;
}
- (UIButton *)button:(NSString *)title action:(SEL)action {
    UIButton *button = [UIButton buttonWithType:UIButtonTypeSystem];
    [button setTitle:title forState:UIControlStateNormal]; [button setTitleColor:[self accent] forState:UIControlStateNormal];
    button.titleLabel.font = [UIFont boldSystemFontOfSize:18];
    button.backgroundColor = [UIColor colorWithRed:.17 green:.15 blue:.21 alpha:1];
    button.layer.cornerRadius = 12; button.layer.borderWidth = 1;
    button.layer.borderColor = [UIColor colorWithRed:.34 green:.27 blue:.40 alpha:1].CGColor;
    [button addTarget:self action:action forControlEvents:UIControlEventTouchUpInside];
    [self.card addSubview:button]; return button;
}
- (void)viewDidLoad {
    [super viewDidLoad];
    self.view.backgroundColor = [UIColor colorWithRed:.08 green:.07 blue:.10 alpha:1];
    self.scroll = [[UIScrollView alloc] initWithFrame:self.view.bounds]; self.scroll.alwaysBounceVertical = YES;
    self.scroll.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    [self.view addSubview:self.scroll]; self.card = [UIView new]; [self.scroll addSubview:self.card];
    self.heading = [self label:30]; self.heading.text = @"FRODO · MIC TEST"; self.heading.textColor = [self accent];
    self.intro = [self label:17]; self.intro.text = @"Тест микрофона iPad → ПК\nТолько запись по кнопке, без помощника и фонового прослушивания.";
    self.address = [self label:16]; self.address.text = @"Приёмник ещё не подключён";
    self.connectButton = [self button:@"Подключить ПК" action:@selector(connect)];
    self.recordButton = [self button:@"●  Записать фразу" action:@selector(toggleRecord)];
    self.recordButton.titleLabel.font = [UIFont boldSystemFontOfSize:25];
    self.clock = [self label:30]; self.clock.text = @"00:00"; self.clock.textAlignment = NSTextAlignmentCenter;
    self.meter = [[UIProgressView alloc] initWithProgressViewStyle:UIProgressViewStyleDefault];
    self.meter.progressTintColor = [self accent]; self.meter.trackTintColor = [UIColor colorWithWhite:.23 alpha:1]; [self.card addSubview:self.meter];
    self.status = [self label:17]; self.status.text = @"Запусти приёмник на ПК. Адрес и PIN вводятся через кнопку выше.";
    self.playButton = [self button:@"▶  Прослушать на iPad" action:@selector(togglePlayback)];
    self.sendButton = [self button:@"Отправить ещё раз" action:@selector(upload)];
    self.hint = [self label:14]; self.hint.textColor = [UIColor colorWithWhite:.65 alpha:1];
    self.hint.text = @"Первое нажатие — запись. Второе — остановить и отправить на ПК. Через 60 секунд запись закончится автоматически. WAV · 16 кГц · моно.";
    NSURLSessionConfiguration *config = [NSURLSessionConfiguration ephemeralSessionConfiguration];
    config.timeoutIntervalForRequest = 15; config.timeoutIntervalForResource = 35; config.requestCachePolicy = NSURLRequestReloadIgnoringLocalCacheData;
    self.network = [NSURLSession sessionWithConfiguration:config delegate:self delegateQueue:nil];
    NSString *cache = NSSearchPathForDirectoriesInDomains(NSCachesDirectory, NSUserDomainMask, YES).firstObject;
    self.waveURL = [NSURL fileURLWithPath:[cache stringByAppendingPathComponent:@"FrodoMicTest.wav"]];
    [[NSFileManager defaultManager] removeItemAtURL:self.waveURL error:NULL];
    self.host = [[NSUserDefaults standardUserDefaults] stringForKey:@"frodo.mic.host"] ?: @"";
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(background) name:UIApplicationDidEnterBackgroundNotification object:nil];
    [[NSNotificationCenter defaultCenter] addObserver:self selector:@selector(interruption:) name:AVAudioSessionInterruptionNotification object:nil];
    [self updateButtons];
}
- (void)viewDidLayoutSubviews {
    [super viewDidLayoutSubviews];
    CGFloat width = MIN(620, self.view.bounds.size.width - 40);
    CGFloat height = MAX(700, self.view.bounds.size.height);
    self.scroll.contentSize = CGSizeMake(self.view.bounds.size.width, height);
    self.card.frame = CGRectMake((self.view.bounds.size.width-width)/2, MAX(20,(height-660)/2), width, 660);
    self.heading.frame = CGRectMake(0,0,width,48); self.intro.frame = CGRectMake(0,52,width,70);
    self.address.frame = CGRectMake(0,128,width,36); self.connectButton.frame = CGRectMake(0,172,width,48);
    self.recordButton.frame = CGRectMake(0,238,width,88); self.clock.frame = CGRectMake(0,336,width,40);
    self.meter.frame = CGRectMake(8,386,width-16,8); self.status.frame = CGRectMake(0,406,width,66);
    self.playButton.frame = CGRectMake(0,482,width,48); self.sendButton.frame = CGRectMake(0,540,width,48);
    self.hint.frame = CGRectMake(0,598,width,62);
}
- (void)updateButtons {
    BOOL busy = self.uploading || self.connecting || self.permissionPending;
    self.connectButton.enabled = !busy && !self.recording;
    self.recordButton.enabled = self.token.length && !busy;
    self.playButton.enabled = self.hasClip && !self.recording && !busy;
    self.sendButton.enabled = self.hasClip && self.token.length && !self.recording && !busy;
    [self.recordButton setTitle:self.recording ? @"■  Остановить и отправить" : @"●  Записать фразу" forState:UIControlStateNormal];
    self.recordButton.backgroundColor = self.recording ? [UIColor colorWithRed:.40 green:.13 blue:.19 alpha:1] : [UIColor colorWithRed:.17 green:.15 blue:.21 alpha:1];
    for (UIButton *button in @[self.connectButton,self.recordButton,self.playButton,self.sendButton]) button.alpha = button.enabled ? 1 : .4;
}
- (void)deactivateAudio {
    [[AVAudioSession sharedInstance] setActive:NO withOptions:AVAudioSessionSetActiveOptionNotifyOthersOnDeactivation error:NULL];
}
- (void)stopPlayback {
    [self.player stop]; self.player = nil; [self.playButton setTitle:@"▶  Прослушать на iPad" forState:UIControlStateNormal];
    if (!self.recording) [self deactivateAudio];
}
- (void)connect {
    [self stopPlayback];
    UIAlertController *alert = [UIAlertController alertControllerWithTitle:@"Приёмник на ПК" message:@"Запусти FrodoMicReceiver.exe и открой localhost:4781 на ПК. Введи его адрес и PIN со страницы." preferredStyle:UIAlertControllerStyleAlert];
    [alert addTextFieldWithConfigurationHandler:^(UITextField *f) { f.placeholder = @"192.168.1.136:4781"; f.text = self.host; f.keyboardType = UIKeyboardTypeURL; f.autocapitalizationType = UITextAutocapitalizationTypeNone; f.autocorrectionType = UITextAutocorrectionTypeNo; }];
    [alert addTextFieldWithConfigurationHandler:^(UITextField *f) { f.placeholder = @"PIN — 6 цифр"; f.keyboardType = UIKeyboardTypeNumberPad; f.secureTextEntry = YES; }];
    [alert addAction:[UIAlertAction actionWithTitle:@"Отмена" style:UIAlertActionStyleCancel handler:nil]];
    [alert addAction:[UIAlertAction actionWithTitle:@"Подключить" style:UIAlertActionStyleDefault handler:^(UIAlertAction *a) {
        NSString *value = [alert.textFields[0].text stringByTrimmingCharactersInSet:[NSCharacterSet whitespaceAndNewlineCharacterSet]];
        if ([value rangeOfString:@"://"].location == NSNotFound) value = [@"http://" stringByAppendingString:value];
        NSURLComponents *url = [NSURLComponents componentsWithString:value]; NSString *pin = alert.textFields[1].text ?: @"";
        NSCharacterSet *digits = [NSCharacterSet decimalDigitCharacterSet];
        if (![url.scheme.lowercaseString isEqualToString:@"http"] || !url.host.length || url.user || url.password || url.query || url.fragment || (url.path.length && ![url.path isEqualToString:@"/"]) || (url.port && (url.port.integerValue<1024 || url.port.integerValue>65535)) || pin.length!=6 || [pin rangeOfCharacterFromSet:[digits invertedSet]].location != NSNotFound) {
            self.status.text = @"Проверь адрес ПК и шестизначный PIN."; return;
        }
        url.port = url.port ?: @4781; url.path = @"";
        self.host = url.URL.absoluteString; self.token = nil;
        [[NSUserDefaults standardUserDefaults] setObject:self.host forKey:@"frodo.mic.host"];
        [self pairWithPin:pin];
    }]];
    [self presentViewController:alert animated:YES completion:nil];
}
- (NSURL *)endpoint:(NSString *)path { return [NSURL URLWithString:[self.host stringByAppendingString:path]]; }
- (void)pairWithPin:(NSString *)pin {
    self.connecting = YES; self.status.text = @"Проверяю приёмник…"; [self updateButtons]; NSUInteger operation = ++self.operation;
    __weak typeof(self) weakSelf = self;
    self.task = [self.network dataTaskWithURL:[self endpoint:@"/api/info"] completionHandler:^(NSData *data, NSURLResponse *response, NSError *error) {
        NSDictionary *info = FMObject(data);
        dispatch_async(dispatch_get_main_queue(), ^{
            typeof(self) self = weakSelf; if (!self || operation!=self.operation) return;
            if (error || ((NSHTTPURLResponse *)response).statusCode!=200 || ![info[@"product"] isEqual:@"frodo-mic-test"]) { self.connecting = NO; self.status.text = @"Приёмник не найден. Проверь адрес, порт 4781 и брандмауэр ПК."; [self updateButtons]; return; }
            NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:[self endpoint:@"/api/pair"]];
            request.HTTPMethod = @"POST"; [request setValue:@"application/json" forHTTPHeaderField:@"Content-Type"];
            request.HTTPBody = [NSJSONSerialization dataWithJSONObject:@{@"pin":pin} options:0 error:NULL];
            self.task = [self.network dataTaskWithRequest:request completionHandler:^(NSData *reply, NSURLResponse *res, NSError *err) {
                NSDictionary *result = FMObject(reply);
                dispatch_async(dispatch_get_main_queue(), ^{
                    typeof(self) self = weakSelf; if (!self || operation!=self.operation) return;
                    self.connecting = NO;
                    if (!err && ((NSHTTPURLResponse *)res).statusCode==200 && [result[@"token"] isKindOfClass:[NSString class]]) { self.token = result[@"token"]; self.address.text = self.host; self.status.text = @"ПК подключён. Нажми «Записать фразу»."; }
                    else self.status.text = [result[@"message"] isKindOfClass:[NSString class]] ? result[@"message"] : @"Не удалось подключиться. Проверь PIN.";
                    [self updateButtons];
                });
            }]; [self.task resume];
        });
    }]; [self.task resume];
}
- (void)toggleRecord {
    if (self.recording) { [self.recorder stop]; return; }
    if (!self.token.length || self.permissionPending || self.uploading) return;
    [self stopPlayback]; self.permissionPending = YES; self.status.text = @"Разреши доступ к микрофону на iPad."; [self updateButtons];
    NSUInteger operation = ++self.operation; __weak typeof(self) weakSelf = self;
    [[AVAudioSession sharedInstance] requestRecordPermission:^(BOOL granted) {
        dispatch_async(dispatch_get_main_queue(), ^{
            typeof(self) self = weakSelf; if (!self || operation!=self.operation) return;
            self.permissionPending = NO;
            if (!granted) { self.status.text = @"Доступ запрещён. Настройки → Конфиденциальность → Микрофон → Frodo Mic Test."; [self updateButtons]; return; }
            if ([UIApplication sharedApplication].applicationState != UIApplicationStateActive) { [self updateButtons]; return; }
            [self beginRecording];
        });
    }];
}
- (void)beginRecording {
    NSError *error = nil; AVAudioSession *session = [AVAudioSession sharedInstance];
    if (![session setCategory:AVAudioSessionCategoryRecord error:&error] || ![session setActive:YES error:&error]) { self.status.text = error.localizedDescription; [self deactivateAudio]; [self updateButtons]; return; }
    NSDictionary *settings = @{ AVFormatIDKey:@(kAudioFormatLinearPCM), AVSampleRateKey:@16000, AVNumberOfChannelsKey:@1, AVLinearPCMBitDepthKey:@16, AVLinearPCMIsFloatKey:@NO, AVLinearPCMIsBigEndianKey:@NO };
    self.hasClip = NO; [[NSFileManager defaultManager] removeItemAtURL:self.waveURL error:NULL];
    self.recorder = [[AVAudioRecorder alloc] initWithURL:self.waveURL settings:settings error:&error];
    self.recorder.delegate = self; self.recorder.meteringEnabled = YES; self.sendOnFinish = YES;
    if (!self.recorder || ![self.recorder prepareToRecord] || ![self.recorder recordForDuration:60]) { self.status.text = error.localizedDescription ?: @"Не удалось начать запись."; self.recorder = nil; [self deactivateAudio]; [self updateButtons]; return; }
    self.recording = YES; [UIApplication sharedApplication].idleTimerDisabled = YES;
    self.status.text = @"● Микрофон включён. Нажми ещё раз, чтобы остановить и отправить.";
    self.meterTimer = [NSTimer scheduledTimerWithTimeInterval:.1 target:self selector:@selector(updateMeter) userInfo:nil repeats:YES];
    [self updateButtons];
}
- (void)updateMeter {
    [self.recorder updateMeters]; self.meter.progress = pow(10, [self.recorder averagePowerForChannel:0]/20.0);
    int seconds = (int)self.recorder.currentTime; self.clock.text = [NSString stringWithFormat:@"%02d:%02d", seconds/60, seconds%60];
}
- (void)finishCaptureUI {
    self.recording = NO; [self.meterTimer invalidate]; self.meterTimer = nil; self.meter.progress = 0;
    [UIApplication sharedApplication].idleTimerDisabled = NO; [self deactivateAudio];
}
- (void)audioRecorderDidFinishRecording:(AVAudioRecorder *)recorder successfully:(BOOL)flag {
    if (recorder != self.recorder) return;
    self.recorder = nil; [self finishCaptureUI];
    self.hasClip = flag && [[[NSFileManager defaultManager] attributesOfItemAtPath:self.waveURL.path error:NULL] fileSize] > 44;
    self.status.text = self.hasClip ? @"Микрофон выключен. Запись готова." : @"Запись не получилась. Попробуй ещё раз."; [self updateButtons];
    if (self.hasClip && self.sendOnFinish) [self upload];
}
- (void)audioRecorderEncodeErrorDidOccur:(AVAudioRecorder *)recorder error:(NSError *)error {
    [self abortCapture]; self.status.text = @"Ошибка записи. Микрофон выключен.";
}
- (void)abortCapture {
    self.sendOnFinish = NO; self.recorder.delegate = nil; [self.recorder stop]; self.recorder = nil;
    if (self.recording) { self.hasClip = NO; [[NSFileManager defaultManager] removeItemAtURL:self.waveURL error:NULL]; }
    [self finishCaptureUI]; [self updateButtons];
}
- (void)upload {
    if (!self.hasClip || !self.token.length || self.uploading || self.recording) return;
    [self stopPlayback]; self.uploading = YES; self.status.text = @"Микрофон выключен. Отправляю WAV на ПК…"; [self updateButtons];
    NSMutableURLRequest *request = [NSMutableURLRequest requestWithURL:[self endpoint:@"/api/clips"]];
    request.HTTPMethod = @"POST"; [request setValue:@"audio/wav" forHTTPHeaderField:@"Content-Type"];
    [request setValue:[@"Bearer " stringByAppendingString:self.token] forHTTPHeaderField:@"Authorization"];
    NSUInteger operation = ++self.operation; __weak typeof(self) weakSelf = self;
    self.task = [self.network uploadTaskWithRequest:request fromFile:self.waveURL completionHandler:^(NSData *data, NSURLResponse *response, NSError *error) {
        NSDictionary *reply = FMObject(data);
        dispatch_async(dispatch_get_main_queue(), ^{
            typeof(self) self = weakSelf; if (!self || operation!=self.operation) return;
            self.uploading = NO; NSInteger status = ((NSHTTPURLResponse *)response).statusCode;
            if (!error && status==200 && [reply[@"seconds"] isKindOfClass:[NSNumber class]]) self.status.text = [NSString stringWithFormat:@"ПК получил %.1f с · 16 кГц · моно. Помощник пока не подключён.", [reply[@"seconds"] doubleValue]];
            else if (status==401) { self.token = nil; self.status.text = @"Приёмник перезапущен. Подключи ПК с новым PIN; запись сохранена на iPad."; }
            else self.status.text = [reply[@"message"] isKindOfClass:[NSString class]] ? reply[@"message"] : @"Не удалось отправить. Запись сохранена: можно прослушать или повторить отправку.";
            [self updateButtons];
        });
    }]; [self.task resume];
}
- (void)togglePlayback {
    if (self.player.playing) { [self stopPlayback]; return; }
    if (!self.hasClip) return;
    NSError *error = nil; AVAudioSession *session = [AVAudioSession sharedInstance];
    if (![session setCategory:AVAudioSessionCategoryPlayback error:&error] || ![session setActive:YES error:&error]) { self.status.text = error.localizedDescription; [self deactivateAudio]; return; }
    self.player = [[AVAudioPlayer alloc] initWithContentsOfURL:self.waveURL error:&error]; self.player.delegate = self;
    if (![self.player play]) { self.status.text = error.localizedDescription ?: @"Не удалось прослушать запись."; [self stopPlayback]; return; }
    [self.playButton setTitle:@"■  Остановить прослушивание" forState:UIControlStateNormal];
}
- (void)audioPlayerDidFinishPlaying:(AVAudioPlayer *)player successfully:(BOOL)flag { [self stopPlayback]; }
- (void)interruption:(NSNotification *)notification {
    if ([notification.userInfo[AVAudioSessionInterruptionTypeKey] unsignedIntegerValue] != AVAudioSessionInterruptionTypeBegan) return;
    dispatch_async(dispatch_get_main_queue(), ^{ if (self.recording) { [self abortCapture]; self.status.text = @"Запись прервана системой. Микрофон выключен; нажми для новой записи."; } [self stopPlayback]; });
}
- (void)background {
    ++self.operation; self.permissionPending = NO; [self.task cancel]; self.uploading = self.connecting = NO;
    BOOL wasRecording = self.recording; [self abortCapture]; [self stopPlayback];
    if (wasRecording) self.status.text = @"Приложение свёрнуто — запись остановлена и отменена.";
    else self.status.text = self.hasClip ? @"Микрофон выключен. Можно прослушать запись или отправить ещё раз." : @"Микрофон выключен.";
    [self updateButtons];
}
- (void)URLSession:(NSURLSession *)session task:(NSURLSessionTask *)task willPerformHTTPRedirection:(NSHTTPURLResponse *)response newRequest:(NSURLRequest *)request completionHandler:(void (^)(NSURLRequest *))completionHandler { completionHandler(nil); }
- (void)dealloc { [[NSNotificationCenter defaultCenter] removeObserver:self]; [self.meterTimer invalidate]; }
@end
