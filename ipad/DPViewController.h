#import <UIKit/UIKit.h>

/// Единственный экран: страница lite.html агента DeckPanel во весь экран. Адрес ПК спрашивается один раз и запоминается.
/// Сменить адрес: удерживать экран двумя пальцами две секунды.
@interface DPViewController : UIViewController <UIWebViewDelegate>
@end
