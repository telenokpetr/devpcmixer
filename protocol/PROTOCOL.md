# Протокол панель ↔ агент (v1, этапы 0, 1, 2 и 3)

Транспорт: WebSocket `ws://<host>:4780/ws`, текстовые кадры, каждый кадр — один JSON-объект с полем `type`.
Запросы могут нести поле `id` (строка); ошибка на такой запрос вернётся с `replyTo = id`.

Служебный HTTP: `GET /api/info` → `{ product, name, version, port }`.
Обнаружение в LAN: UDP-broadcast строки `DECKPANEL_DISCOVER_V1` на порт 4781, ответ JSON `{ product, name, port, version }`.

## Сопряжение

1. Панель шлёт `hello`. Соединения с loopback доверенные автоматически.
2. Если в `welcome` пришло `paired: false`, панель запрашивает у пользователя PIN (его показывает трей агента) и шлёт `pair`.
3. В ответ приходит `paired` с токеном. Панель хранит токен и передаёт его в следующих `hello`.
4. PIN одноразовый, живёт 5 минут. Попытки считаются на PIN: после 3 неверных PIN становится недействительным (ответ `pin_locked`, верный PIN тоже не принимается), нужен новый PIN из трея «Подключить планшет». Неверный PIN получает `pin_invalid` с числом оставшихся попыток в `message`. То же для `POST /api/widget/pair`: статус 403 и `error: "pin_locked"`.

## Панель → агент

| type | поля | назначение |
|---|---|---|
| `hello` | `clientName`, `token?` | представиться; в ответ `welcome`, при успехе ещё и `snapshot` |
| `pair` | `pin`, `clientName` | сопряжение по PIN; ответ `paired` + `snapshot` или `error` |
| `ping` | — | ответ `pong` |
| `get_snapshot` | — | полный снимок конфига и состояния |
| `get_monitors` | — | получить список мониторов и профилей дисплеев |
| `set_page` | `pageId` | переключить активную страницу активного профиля |
| `set_profile` | `profileId` | переключить активный профиль |
| `subscribe` | `streams[]` | подписаться на потоки; сейчас доступен `metrics` |
| `unsubscribe` | `streams[]` | отписаться; без подписчиков агент не опрашивает датчики |
| `set_volume` | `channel`, `mix`, `value` 0..100 | громкость канала в миксе `creator` или `audience` |
| `set_app` | `process`, и одно из `volume` 0..100, `muted`, `reset: true` | своя громкость или mute приложения (приоритетнее фейдера канала); `reset` возвращает приложение под управление канала. В `apps[]` у такого приложения `custom: true` |
| `set_mute` | `channel`, `mix`, `muted` | выключить звук канала в миксе |
| `set_mix` | `mix` | активный микс, который показывают и правят панели |
| `set_link` | `link` | связать миксы: движение одного двигает другой на ту же разницу, mute действует на оба |
| `set_mute_all` | `muted` | выключить звук всех приложений и микрофона; при отключении возвращается прежнее состояние |
| `assign_app` | `process`, `channel` | привязать приложение (имя процесса) к каналу, кроме микрофона |
| `set_brightness` | `monitorId`, `value` 0..100 | задать яркость монитора (DDC/CI или WMI) |
| `set_contrast` | `monitorId`, `value` 0..100 | задать контраст монитора (DDC/CI) |
| `set_monitor_input` | `monitorId`, `inputCode` | переключить видеовход монитора (VCP 0x60) |
| `set_display_topology` | `topology` | топология дисплеев Windows: `internal`, `clone`, `extend`, `external` |
| `save_display_profile` | `name` | сохранить текущую конфигурацию дисплеев в именованный профиль |
| `apply_display_profile` | `profileId` | применить сохранённый профиль дисплеев |
| `delete_display_profile` | `profileId` | удалить профиль дисплеев |

## Агент → панель

| type | поля |
|---|---|
| `welcome` | `agent {name, version, port}`, `paired`, `deviceId?` |
| `paired` | `token`, `deviceId` |
| `pong` | `t` (unix ms) |
| `snapshot` | `agent`, `profiles[]`, `channels[]`, `activeProfileId`, `activePageId` |
| `state` | `activeProfileId`, `activePageId` — рассылается всем при изменении |
| `error` | `code`, `message`, `replyTo?` |
| `metrics_info` | `hardware`, `catalog[]`, `warnings[]` — после подписки на `metrics`, когда готов первый замер |
| `metrics` | `t` (unix ms), `v{id: число или null}`, `cores[]` — раз в секунду подписанным панелям |
| `mixer` | состояние микшера, см. ниже; приходит после входа и при любом изменении всем панелям |
| `vu` | `t`, `levels{канал: 0..100}` — 25 раз в секунду подписанным на поток `vu` |
| `monitors` | состояние мониторов и профилей дисплеев (рассылается после входа и при изменениях) |

Коды ошибок: `bad_json`, `bad_request`, `unauthorized`, `pin_expired`, `pin_invalid`, `pin_locked`, `not_found`, `unknown_type`, `unknown_stream`. Команды микшера с неверными полями получают `bad_request`; неизвестный канал в `set_volume` и `set_mute` молча игнорируется.

## Модель данных в `snapshot`

```
profiles[]: { id, name, activePageId, pages[] }
pages[]:    { id, name, tracks[], actions[] }
tracks[]:   { index, channel?, name, icon, color }
actions[]:  { index, actionType?, name, icon, params{} }
channels[]: { id, name, kind: "playback" | "input" }
```

## Поток метрик

`subscribe {streams:["metrics"]}` запускает опрос датчиков, пока подписан хотя бы один клиент. Повторная подписка той же
сессии игнорируется. Ответ приходит асинхронно: первый замер может занять несколько секунд, поэтому остальные команды
в это время обрабатываются как обычно.

```
metrics_info: {
  hardware: { cpuName?, cpuCores, gpuName?, ramTotalGb, drives: [{ letter, label, totalGb }] },
  catalog:   [{ id, label, unit, group, max? }],
  warnings:  ["…"]
}
metrics: { t, v: { "cpu.load": 12.5, "cpu.temp": null, … }, cores: [28.1, 15.6, …] }
```

`null` или отсутствие ключа означает, что датчик недоступен (нет драйвера, нет прав администратора, нет такого устройства).
Панель показывает прочерк.

| id | единица | примечание |
|---|---|---|
| `cpu.load`, `gpu.load`, `gpu.mem`, `ram.load`, `disk.activity` | % | |
| `cpu.temp`, `gpu.temp`, `disk.temp` | °C | температура CPU требует прав администратора и драйвера PawnIO; `disk.temp` — самый горячий доступный датчик накопителей, `null`, если датчика нет |
| `cpu.power`, `gpu.power` | Вт | CPU: как и температура |
| `cpu.clock`, `gpu.clock` | МГц | CPU: как и температура |
| `ram.used` | ГБ | физическая память |
| `net.down`, `net.up` | Б/с | сумма по физическим адаптерам со статусом Up |
| `disk.read`, `disk.write` | Б/с | сумма по накопителям; без прав администратора берутся из счётчиков Windows, если они исправны |
| `disk.used.<буква>` | % | заполненность каждого фиксированного диска, список дисков в `hardware.drives` |

## Погода

Сообщение `weather` дополнительно передаёт `updatedAt` — время замера в ISO 8601.
Голосовые часы используют его, чтобы не озвучивать погоду старше трёх часов как текущую.
Остальные поля: `city`, `temperature`, `code`, `condition`, `windSpeed`, необязательные
`feelsLike`, `humidity`, `precipitation`. В старом сообщении без `updatedAt` клиент
использует время получения. В 08:00 и 20:00 объявление погоды следует за временем
на выбранном для этого часа языке; значения без измерения пропускаются.

Дополнительные поля: `source` (например, `RP5`), `sourceUrl`, `forecastAt` (ISO 8601
с часовым смещением места прогноза), `pressureMmHg`. Для RP5 данные берутся из
метрических колонок почасовой таблицы: сначала для текущего часа, а при отсутствии
такого столбца — ближайший момент не дальше 90 минут. `updatedAt` означает время
успешной загрузки, а `forecastAt` — время, на которое рассчитан прогноз.

## Микшер

```
mixer: {
  activeMix: "creator" | "audience", link, muteAll, device?,
  devices: [{ id, name, isDefault, isDefaultCommunications, flow, volume, muted, volumeAvailable, volumeSource }],
  audienceDeviceId?: "...",
  audience?: { enabled, active, message, sources },   // состояние выхода Audience: message объясняет, что происходит или что не так
  channels: [{ id, creator, audience, creatorMuted, audienceMuted, available, engaged }],
  apps:     [{ process, name, channel, volume, muted, active }]
}
vu: { t, levels: { game, chat, music, system, aux, mic, linein } }   // целые 0..100
```

- **Каналы** фиксированные: `game`, `chat`, `music`, `system`, `aux`, `mic`, `linein`. `linein` пока недоступен (`available: false`).
- **Приложения** группируются по процессу (у браузера десятки сессий). Правила привязки по умолчанию: Discord, Telegram,
  Teams, Zoom и подобные в `chat`; Spotify, VLC, foobar2000 и подобные в `music`; системные звуки в `system`;
  всё остальное в `game`. Меняются командой `assign_app` и хранятся в конфиге.
- **`engaged`**: пока канал не тронут, он только показывает текущую громкость приложений из Windows и ничего не меняет.
  Первое движение фейдера или mute включает канал, после этого его громкость применяется ко всем приложениям канала,
  в том числе к запущенным позже. Так агент не меняет громкость программ при старте.
- **Микс `creator`** — это реальный вывод в ваши наушники или динамики (управляет выводом Windows по умолчанию).
- **Микс `audience`** — микс для зрителей стрима. Агент захватывает звук каждого приложения отдельно, умножает на уровень Audience и играет смесь на устройство `audienceDeviceId` (виртуальный кабель, например VB-Audio Virtual Cable; основное устройство вывода отклоняется). В OBS берётся противоположный конец кабеля («CABLE Output»). Уровень Audience не зависит от Creator. Микрофон и системные звуки в этот микс не входят. Состояние выхода приходит в поле `audience`.
- **Устройства вывода (`devices`)**:
  - `set_default_device`: мгновенно переключает устройство Windows по умолчанию через COM `IPolicyConfig::SetDefaultEndpoint` (`{ "type": "set_default_device", "deviceId": "..." }`).
  - `set_audience_device`: назначает или сбрасывает устройство для микса зрителей (`{ "type": "set_audience_device", "deviceId": "..." | null }`).
  - `set_device_volume`: изменяет общую громкость или mute любого аудиоустройства (`{ "type": "set_device_volume", "deviceId": "...", "volume": 75, "muted": false }`).
    Для `volumeSource: "sinilink"` значение относится к внутренней громкости усилителя, нормированной на 0–100 (30 реальных шагов), а не к программному усилению Windows. `volumeAvailable: false` означает отсутствие связи; запись недоступна и не переключается на Windows. Старые агенты могут не передавать эти поля: по умолчанию источник `windows`, управление доступно. BLE mute ставит внутреннюю громкость в ноль, unmute восстанавливает последнее прочитанное ненулевое значение.
- **Микрофон** управляет устройством записи по умолчанию напрямую.
- **`vu`**: уровень пика по шкале от -60 до 0 дБ; для канала берётся самое громкое из его приложений.
  Дополнительный ключ `master` содержит измерение основного устройства вывода Windows для стрелочного прибора.
  Если датчик недоступен, ключ отсутствует. Это измерение сигнала, а не положение регулятора громкости.
  Если звуковой подсистемы нет, поток идёт с нулями.
- Показаны приложения только на устройстве вывода по умолчанию.

## Мониторы и профили дисплеев

```
monitors: {
  monitors: [{
    id, name, isInternal, brightness, contrast,
    supportedCapabilities: ["brightness", "contrast", "input"],
    inputs: [{ code: 15, name: "DisplayPort 1" }, { code: 17, name: "HDMI 1" }],
    activeInput: 15,
    isOnline: true
  }],
  profiles: [{ id, name, topology, encodedConfig }],
  activeProfileId,
  currentTopology: "extend" | "clone" | "internal" | "external"
}
```

- **DDC/CI**: аппаратное управление яркостью, контрастом и переключением видеовходов через `dxva2.dll`.
  Команды дебаунсятся (не спамят шину I2C при перемещении ползунка).
- **Встроенные экраны (ноутбуки)**: управление яркостью через WMI (`root\wmi: WmiMonitorBrightness` / `WmiMonitorBrightnessMethods`).
- **Топологии дисплеев**: переключение в один клик через Windows CCD API (`SetDisplayConfig`):
  - `internal`: Только экран ПК
  - `clone`: Повторяющийся
  - `extend`: Расширить
  - `external`: Только второй экран
- **Профили**: снимок активных путей и режимов мониторов (`QueryDisplayConfig`) с возможностью сохранения в именованный профиль и восстановления.

## Действия и плагины (Этап 4)

### Каталог действий (`action_descriptors`)

Рассылается при подключении или по запросу `get_action_descriptors`:

```json
{
  "type": "action_descriptors",
  "descriptors": [
    {
      "type": "hotkey",
      "name": "Горячая клавиша",
      "category": "Система",
      "defaultIcon": "⌨️",
      "parameters": [{ "name": "keys", "label": "Комбинация клавиш", "type": "text", "defaultValue": "Ctrl+C" }]
    },
    { "type": "launch", "name": "Запуск файла или URL", "category": "Система", "defaultIcon": "🚀", "parameters": [{ "name": "target", "label": "Путь к файлу или URL", "type": "text" }] },
    { "type": "system.lock", "name": "Заблокировать ПК", "category": "Система", "defaultIcon": "🔒", "parameters": [] },
    { "type": "system.sleep", "name": "Спящий режим", "category": "Система", "defaultIcon": "💤", "parameters": [] },
    { "type": "audio.mute_all", "name": "Заглушить всё (Mute All)", "category": "Аудио", "defaultIcon": "🔇", "parameters": [] },
    { "type": "audio.mute_channel", "name": "Mute канала", "category": "Аудио", "defaultIcon": "🔈", "parameters": [{ "name": "channel", "label": "Канал", "type": "select" }] },
    { "type": "audio.link_toggle", "name": "Связать миксы (Link)", "category": "Аудио", "defaultIcon": "🔗", "parameters": [] },
    { "type": "media.play_pause", "name": "Воспроизведение / Пауза", "category": "Медиа", "defaultIcon": "⏯", "parameters": [] },
    { "type": "media.next", "name": "Следующий трек", "category": "Медиа", "defaultIcon": "⏭", "parameters": [] },
    { "type": "media.prev", "name": "Предыдущий трек", "category": "Медиа", "defaultIcon": "⏮", "parameters": [] },
    { "type": "media.stop", "name": "Остановить воспроизведение", "category": "Медиа", "defaultIcon": "⏹", "parameters": [] },
    { "type": "obs.scene", "name": "Переключить сцену OBS", "category": "OBS Studio", "defaultIcon": "🎬", "parameters": [{ "name": "scene", "label": "Название сцены", "type": "text" }] },
    { "type": "obs.stream_toggle", "name": "Трансляция (OBS)", "category": "OBS Studio", "defaultIcon": "📡", "parameters": [] },
    { "type": "obs.record_toggle", "name": "Запись (OBS)", "category": "OBS Studio", "defaultIcon": "⏺️", "parameters": [] },
    { "type": "obs.record_pause", "name": "Пауза записи (OBS)", "category": "OBS Studio", "defaultIcon": "⏸️", "parameters": [] },
    { "type": "obs.mute_source", "name": "Mute источника OBS", "category": "OBS Studio", "defaultIcon": "🎙️", "parameters": [{ "name": "inputName", "label": "Источник", "type": "text" }] }
  ]
}
```

### Динамическое состояние (`actions_state`)

Рассылается при любых изменениях медиа, статуса OBS или слотов:

```json
{
  "type": "actions_state",
  "media": {
    "isPlaying": true,
    "title": "Песня",
    "artist": "Исполнитель",
    "album": "Альбом"
  },
  "obs": {
    "connected": true,
    "streaming": false,
    "recording": true,
    "currentScene": "Game",
    "scenes": ["Game", "Chat", "BRB"]
  },
  "discord": {
    "connected": true,
    "muted": false,
    "deafened": false,
    "username": "Streamer"
  },
  "slots": {
    "0": { "active": true, "title": "Play/Pause", "subtitle": "Песня", "icon": "⏸" }
  }
}
```

### Команды панели

- **`run_action`**: выполнить действие по индексу слота или напрямую по типу:
  - `{ "type": "run_action", "slotIndex": 0, "id": "req-1" }`
  - `{ "type": "run_action", "actionType": "media.play_pause", "params": {}, "id": "req-2" }`
  - Ответ: `{ "type": "action_result", "success": true, "replyTo": "req-1" }`
- **`set_action_slot`**: настроить слот действия на странице:
  - `{ "type": "set_action_slot", "pageId": "...", "index": 0, "actionType": "media.play_pause", "name": "Воспроизведение", "icon": "▶", "params": {} }`
  - Для вывода показателей системы используются типы `metric.cpu_load`, `metric.cpu_temp`, `metric.gpu_load`, `metric.gpu_temp`, `metric.ram_load`, `metric.ram_free`, `metric.ram_used`, `metric.disk_activity`, `metric.net_down`, `metric.net_up`, `metric.sensor`. Агент автоматически транслирует живые форматированные значения в поле `subtitle` слота и переводит в статус `active` (предупреждение) при превышении порогов (нагрузка >85%, температура >80°C).
- **`set_track_slot`**: настроить слот трека (энкодер/колонка) на странице:
  - `{ "type": "set_track_slot", "pageId": "...", "index": 1, "channel": "metric:gpu.temp", "name": "GPU", "icon": "🔥", "color": "#ef4444" }`
  - Поддерживает стандартные аудиоканалы (`game`, `chat`, `music`, `system`, `aux`, `mic`, `linein`) или режим монитора системы в стиле OpenStream100 (`metric:cpu.load`, `metric:cpu.temp`, `metric:gpu.load`, `metric:gpu.temp`, `metric:ram.load`, `metric:ram.free`, `metric:disk.activity`, `metric:net.down`). В режиме метрики отображает живой вертикальный уровень, крупный цифровой индикатор и мини-график истории тренда.
- **`get_action_descriptors`**: запросить актуальный каталог доступных действий.
- **`obs_connect`**: настроить адрес и пароль подключения к OBS Studio WebSocket v5:
  - `{ "type": "obs_connect", "url": "ws://localhost:4455", "password": "..." }`

### Профили и страницы

- **`set_profile`**: переключить активный профиль (`{ "type": "set_profile", "profileId": "..." }`).
- **`create_profile`**: создать новый профиль (`{ "type": "create_profile", "name": "Стриминг", "copyFromProfileId": "..." }`, лимит 12 профилей).
- **`rename_profile`**: переименовать профиль (`{ "type": "rename_profile", "profileId": "...", "name": "Новое имя" }`).
- **`duplicate_profile`**: клонировать существующий профиль с его страницами и слотами (`{ "type": "duplicate_profile", "profileId": "...", "name": "Копия" }`).
- **`delete_profile`**: удалить профиль (`{ "type": "delete_profile", "profileId": "..." }`, нельзя удалить единственный).
- **`set_page`**: переключить активную страницу (`{ "type": "set_page", "pageId": "..." }`).
- **`create_page`**: добавить страницу в профиль (`{ "type": "create_page", "profileId": "...", "name": "Страница 3" }`, лимит 8 страниц).
- **`rename_page`**: переименовать страницу (`{ "type": "rename_page", "pageId": "...", "name": "Новое имя", "profileId": "..." }`).
- **`delete_page`**: удалить страницу (`{ "type": "delete_page", "pageId": "...", "profileId": "..." }`, нельзя удалить единственную оставшуюся).
- **`move_page`**: переместить страницу в списке (`{ "type": "move_page", "pageId": "...", "delta": -1 | 1, "profileId": "..." }`).

Любое изменение структуры профилей/страниц сохраняется в `config.json` и немедленно рассылает всем подключённым клиентам обновлённые `snapshot` и `state`.

## Аппаратный протокол консоли (Serial / UART / USB-CDC)

Физические контроллеры (ESP32, Arduino, Raspberry Pi Pico, STM32) взаимодействуют с ПК-агентом через последовательный порт:
- **Параметры порта**: 115200 бод, 8 бит данных, 1 стоп-бит, без контроля чётности (8N1), перевод строки `\n` или `\r\n`.
- **Автообнаружение**: агент DeckPanel периодически опрашивает свободные COM-порты, посылая `PING`. При получении `PONG`, `WELCOME` или приветствия устройство сразу вводится в работу.
- **Поддержка форматов**: протокол поддерживает как ультра-компактные строчные ASCII-команды для контроллеров с малой памятью, так и стандартные JSON-пакеты.

### Команды: Контроллер → Агент

| Команда | Пример | Описание |
|---|---|---|
| `HELLO` | `HELLO` | Приветствие при старте контроллера. Агент отвечает `WELCOME DeckPanel <версия>` и синхронизирует состояние всех 4 треков. |
| `PING` | `PING` | Проверка связи (keepalive). Агент отвечает `PONG`. |
| `ENC <idx> <delta>` | `ENC 0 +2`<br>`ENC 1 -1` | Поворот энкодера канала с индексом `idx` (0..3). `delta` — количество шагов со знаком. Агент корректирует громкость на `delta * volumeStep` (по умолчанию шаг 2%) с ограничением 0..100% и присылает обновлённую строку `TRACK`. |
| `ENC_BTN <idx>` | `ENC_BTN 0` | Нажатие кнопки энкодера (короткий клик). Агент инвертирует статус Mute для соответствующего канала и возвращает `TRACK`. Синонимы: `ENC_CLICK`, `ENC_MUTE`. |
| `BTN <idx>` | `BTN 2` | Нажатие физической кнопки действия (0..7). Агент исполняет действие соответствующего слота на активной странице (`ActionSlot[idx]`) и возвращает `ACT_OK <idx>`. Синонимы: `BUTTON`, `ACT`. |
| `PAGE_NEXT` | `PAGE_NEXT` | Переключение на следующую страницу активного профиля. Агент возвращает `PAGE <idx> <имя>`. Синоним: `NEXT_PAGE`. |
| `PAGE_PREV` | `PAGE_PREV` | Переключение на предыдущую страницу профиля. Агент возвращает `PAGE <idx> <имя>`. Синоним: `PREV_PAGE`. |
| `PAGE <id_or_idx>` | `PAGE 1` | Прямое переключение на страницу по индексу (0-based) или идентификатору `pageId`. |
| JSON-команда | `{"type":"set_volume","channel":"game","mix":"creator","value":80}` | Контроллер может отправлять любые стандартные JSON-команды DeckPanel v1. |

### Сообщения: Агент → Контроллер

| Сообщение | Пример | Описание |
|---|---|---|
| `WELCOME` | `WELCOME DeckPanel 0.1.0` | Ответ на `HELLO` или инициализация порта агентом. |
| `PAGE` | `PAGE 0 Стриминг` | Сообщает активный индекс и название страницы. |
| `TRACK` | `TRACK 0 game 65 0 Game #ffc83d` | Передаёт параметры трека: `<индекс 0..3> <id_канала> <громкость 0..100> <mute 0/1> <имя> <цвет_hex>`. Приходит при изменении громкости, mute или назначении канала. Пробелы в имени заменяются на `_`. |
| `VU` | `VU 78,45,12,0` | 25 раз в секунду транслирует текущие пиковые уровни громкости (0..100) для четырёх каналов активной страницы. |
| `METRICS` | `METRICS 24 62 48` | Периодическая трансляция сводных системных показателей: `<CPU_load%> <GPU_temp°C> <RAM_used%>`. |
| `ACT` | `ACT 0 Сцена_Game 🎬 1` | Трансляция состояния слота действия: `<индекс> <название> <иконка> <активен 0/1>`. |
| `ACT_OK` | `ACT_OK 0` | Подтверждение успешного выполнения действия кнопки. |

