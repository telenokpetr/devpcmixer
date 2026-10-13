# DeckPanel

Панель управления ПК по образцу Hercules Stream 200 XLR: микшер по приложениям, мониторы, показатели системы,
кнопки действий. Агент работает на Windows, панель открывается на планшете или на самом ПК.

План: [PLAN.md](PLAN.md). Протокол: [protocol/PROTOCOL.md](protocol/PROTOCOL.md).

## Структура

```
agent/   .NET 8: DeckPanel.Core (модели, конфиг, сопряжение, состояние), DeckPanel.Agent (трей, WebSocket, раздача панели), DeckPanel.Tests
panel/   веб-панель на Vite + Svelte 5, собирается в agent/DeckPanel.Agent/wwwroot
protocol/ описание сообщений
```

## Сборка и запуск

Требуется .NET 8 SDK и Node 20+.

```bash
cd panel && npm install && npm run build
```

```bash
cd agent && dotnet build && dotnet run --project DeckPanel.Agent -- --console
```

Агент поднимает `http://localhost:4780/`, в трее появляется иконка. Пункт «Подключить планшет» показывает
адрес в локальной сети и 6-значный PIN. На планшете откройте этот адрес в браузере и введите PIN.

Разработка панели с горячей перезагрузкой: `cd panel && npm run dev` (запросы `/ws` и `/api` проксируются на агент).

Тесты: `cd agent && dotnet test`. Живые проверки протокола против запущенного агента: `node tests/smoke/protocol.mjs`,
`node tests/smoke/metrics.mjs --print`, `node tests/smoke/mixer.mjs --print`, `node tests/smoke/pairing.mjs <ip:порт> <PIN>` (нужен Node 22).
`mixer.mjs --touch-audio` дополнительно на секунду меняет громкость самого громкого приложения и возвращает её обратно, запускайте только у себя.
Эти же проверки, кроме сопряжения, выполняются в CI.

Конфиг: `%AppData%\DeckPanel\config.json`.

## Микшер

Экран «Микшер» показывает фейдеры каналов Game, Chat, Music, System, Aux, Mic с живыми индикаторами уровня. Фейдер канала
задаёт громкость всех его приложений, кнопка M выключает звук. Экран «Приложения» привязывает программы к каналам.
Пока канал не тронут, приложения остаются на своей громкости. Подробности и ограничения: `protocol/PROTOCOL.md`, раздел «Микшер».

## Метрики системы и права администратора

Экран «Система» показывает CPU, GPU, память, сеть и диски. Данные собирает LibreHardwareMonitor и датчики Windows.
Часть датчиков требует прав администратора: температура, мощность и частота CPU, активность и скорость дисков.
Запустить от администратора можно из трея («Перезапустить от администратора») или флагом `--elevate`.
Для температуры процессоров AMD и новых Intel дополнительно нужен драйвер PawnIO (`winget install namazso.PawnIO`).
Все датчики, которые видит библиотека, выводит `DeckPanel.Agent.exe --dump-sensors`.

Флаги агента: `--console`, `--no-tray`, `--verbose`, `--port N`, `--config путь`, `--elevate`, `--exit-after секунды`.

## Шрифт

Интерфейс панели использует Helvetica Neue (начертания Light, Roman, Medium, Bold в `panel/public/fonts`).
Это коммерческий шрифт: репозиторий должен оставаться приватным, пока не появится лицензия на распространение.
