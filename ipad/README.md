# DeckPanel для старых iPad (джейлбрейк, iOS 9)

Приложение-обёртка: показывает страницу `lite.html` агента DeckPanel во весь экран. Экран не гаснет, пока приложение открыто.
Адрес ПК спрашивается при первом запуске и запоминается; сменить: удерживать экран двумя пальцами две секунды.

## Установка на iPad

1. Скопируйте `DeckPanel-iPad-0.3.7.deb` на iPad через файловый менеджер или `scp`.
2. В Filza откройте файл и нажмите «Установить», либо по SSH: `dpkg -i DeckPanel-iPad-0.3.7.deb && uicache`.
3. Запустите «DeckPanel», введите адрес вида `192.168.1.5:4780` (из окна 📱 на ПК), затем PIN.

В версии 0.1.1 исправлен разбор полного HTTP-адреса. Новый дизайн страницы загружается с ПК:
обновите также веб-панель агента. Круглые регуляторы меняются движением пальца вверх/вниз,
кнопки ‹/› переключают банки по четыре канала. C/A показывают уровни Creator/Audience.

## Сборка

Нужны WSL (Ubuntu) с [theos](https://theos.dev), SDK `iPhoneOS9.3.sdk` и toolchain для Linux.

```bash
export THEOS=~/theos
cp -r ipad ~/DeckPanelPad && cd ~/DeckPanelPad
make package FINALPACKAGE=1      # packages/app.deckpanel.pad_0.3.7_iphoneos-arm.deb
```

Иконки генерирует `assets/icon`-скрипт из `deckpanel-512.png`; готовые лежат в `Resources`.
