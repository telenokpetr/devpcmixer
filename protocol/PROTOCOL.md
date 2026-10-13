# Протокол панель ↔ агент (v1, этапы 0, 1 и 2)

Транспорт: WebSocket `ws://<host>:4780/ws`, текстовые кадры, каждый кадр — один JSON-объект с полем `type`.
Запросы могут нести поле `id` (строка); ошибка на такой запрос вернётся с `replyTo = id`.

Служебный HTTP: `GET /api/info` → `{ product, name, version, port }`.
Обнаружение в LAN: UDP-broadcast строки `DECKPANEL_DISCOVER_V1` на порт 4781, ответ JSON `{ product, name, port, version }`.

## Сопряжение

1. Панель шлёт `hello`. Соединения с loopback доверенные автоматически.
2. Если в `welcome` пришло `paired: false`, панель запрашивает у пользователя PIN (его показывает трей агента) и шлёт `pair`.
3. В ответ приходит `paired` с токеном. Панель хранит токен и передаёт его в следующих `hello`.
4. PIN одноразовый, живёт 5 минут, после 5 неверных попыток сбрасывается.

## Панель → агент

| type | поля | назначение |
|---|---|---|
| `hello` | `clientName`, `token?` | представиться; в ответ `welcome`, при успехе ещё и `snapshot` |
| `pair` | `pin`, `clientName` | сопряжение по PIN; ответ `paired` + `snapshot` или `error` |
| `ping` | — | ответ `pong` |
| `get_snapshot` | — | полный снимок конфига и состояния |
| `set_page` | `pageId` | переключить активную страницу активного профиля |
| `set_profile` | `profileId` | переключить активный профиль |
| `subscribe` | `streams[]` | подписаться на потоки; сейчас доступен `metrics` |
| `unsubscribe` | `streams[]` | отписаться; без подписчиков агент не опрашивает датчики |
| `set_volume` | `channel`, `mix`, `value` 0..100 | громкость канала в миксе `creator` или `audience` |
| `set_mute` | `channel`, `mix`, `muted` | выключить звук канала в миксе |
| `set_mix` | `mix` | активный микс, который показывают и правят панели |
| `set_link` | `link` | связать миксы: движение одного двигает другой на ту же разницу, mute действует на оба |
| `set_mute_all` | `muted` | выключить звук всех приложений и микрофона; при отключении возвращается прежнее состояние |
| `assign_app` | `process`, `channel` | привязать приложение (имя процесса) к каналу, кроме микрофона |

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
| `cpu.temp`, `gpu.temp` | °C | температура CPU требует прав администратора и драйвера PawnIO |
| `cpu.power`, `gpu.power` | Вт | CPU: как и температура |
| `cpu.clock`, `gpu.clock` | МГц | CPU: как и температура |
| `ram.used` | ГБ | физическая память |
| `net.down`, `net.up` | Б/с | сумма по физическим адаптерам со статусом Up |
| `disk.read`, `disk.write` | Б/с | сумма по накопителям; без прав администратора берутся из счётчиков Windows, если они исправны |
| `disk.used.<буква>` | % | заполненность каждого фиксированного диска, список дисков в `hardware.drives` |

## Микшер

```
mixer: {
  activeMix: "creator" | "audience", link, muteAll, device?,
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
- **Микс `creator`** это реальный звук. **Микс `audience`** хранится и синхронизируется между панелями, но отдельного
  выхода для зрителей пока нет, поэтому на звук он не влияет.
- **Микрофон** управляет устройством записи по умолчанию напрямую.
- **`vu`**: уровень пика по шкале от -60 до 0 дБ; для канала берётся самое громкое из его приложений.
  Если звуковой подсистемы нет, поток идёт с нулями.
- Показаны приложения только на устройстве вывода по умолчанию.

## Что добавится дальше

- Этап 1б: отдельный выход Audience (виртуальный кабель), переключение устройства вывода, громкость наушников.
- Этап 3: `set_brightness`, `set_display_profile`, `monitor_input`.
- Этап 4: `run_action`, события `action_state`.
