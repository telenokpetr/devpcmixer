// Проверка выхода Audience от начала до конца на реальном железе. Не входит в CI: нужны VB-Audio Virtual Cable,
// ffmpeg и ffplay в PATH. Запуск: node tests/manual/audience-e2e.mjs [ws://localhost:4780/ws]
//
// Сценарий: ffplay играет тихий тон на устройство по умолчанию (будет слышен очень тихий звук около минуты),
// агент направляет его в виртуальный кабель, ffmpeg записывает «CABLE Output» и измеряет пиковый уровень.
// Проверяется главное свойство: уровень Audience не зависит от уровня и mute Creator.
import { spawn, spawnSync } from 'node:child_process'

const url = process.argv[2] ?? 'ws://localhost:4780/ws'
const RECORD_DEVICE = 'CABLE Output (VB-Audio Virtual Cable)'

class Stop extends Error {}
const fail = m => {
  console.error('FAIL:', m)
  if (mixer) console.error('состояние:', JSON.stringify({ channels: mixer.channels?.filter(c => c.engaged || c.id === 'game'), apps: mixer.apps, audience: mixer.audience }))
  throw new Stop(m) // прерывает сценарий; состояние возвращает обработчик ниже
}
const abort = e => {
  if (!(e instanceof Stop)) console.error(e)
  cleanup()
  restore()
  setTimeout(() => process.exit(1), 800) // даём вернуть состояние до выхода
}
process.on('uncaughtException', abort)
process.on('unhandledRejection', abort)
const ok = m => console.log('ok:', m)
const sleep = ms => new Promise(r => setTimeout(r, ms))

let tone = null
let snapshot = null   // исходное состояние каналов и привязок приложений
function restore() {
  if (!snapshot || ws.readyState !== WebSocket.OPEN) return
  send({ type: 'set_audience_device', deviceId: '' })
  for (const a of snapshot.apps) send({ type: 'assign_app', process: a.process, channel: a.channel })
  for (const c of snapshot.channels) {
    send({ type: 'set_volume', channel: c.id, mix: 'creator', value: c.creator })
    send({ type: 'set_volume', channel: c.id, mix: 'audience', value: c.audience })
    send({ type: 'set_mute', channel: c.id, mix: 'creator', muted: c.creatorMuted })
    send({ type: 'set_mute', channel: c.id, mix: 'audience', muted: c.audienceMuted })
  }
}
function cleanup() { try { tone?.kill() } catch { /* уже завершился */ } }
process.on('exit', cleanup)

// ---------------------------------------------------------------- WebSocket
const ws = new WebSocket(url)
let mixer = null
ws.onmessage = e => { const m = JSON.parse(e.data); if (m.type === 'mixer') mixer = m }
ws.onerror = () => fail('нет связи с агентом')
const send = o => ws.send(JSON.stringify(o))
await new Promise(r => (ws.onopen = r))
send({ type: 'hello', clientName: 'audience-e2e' })
const until = async (pred, ms, what) => {
  const end = Date.now() + ms
  while (Date.now() < end) { if (mixer && pred(mixer)) return mixer; await sleep(100) }
  fail('не дождались: ' + what)
}
await until(() => true, 10000, 'состояние микшера')
snapshot = JSON.parse(JSON.stringify({ apps: mixer.apps, channels: mixer.channels }))

// ---------------------------------------------------------------- измерение уровня на кабеле
function record(seconds = 2.5) {
  const r = spawnSync('ffmpeg', ['-hide_banner', '-loglevel', 'info', '-f', 'dshow', '-i', `audio=${RECORD_DEVICE}`,
    '-t', String(seconds), '-af', 'volumedetect', '-f', 'null', '-'], { encoding: 'utf8', timeout: 30000 })
  const text = (r.stderr ?? '') + (r.stdout ?? '')
  const m = text.match(/max_volume:\s*(-?[\d.]+|-inf) dB/)
  if (!m) fail('ffmpeg не смог записать «' + RECORD_DEVICE + '»:\n' + text.split('\n').slice(-6).join('\n'))
  return m[1] === '-inf' ? -120 : parseFloat(m[1])
}
// Уровни сравниваем по пику, который Windows видит на входе кабеля (агент с ключом --session-peak): запись через dshow
// слишком шумная для допуска в пару дБ. Саму запись с «CABLE Output» используем для проверок «есть звук / тишина».
const AGENT_EXE = process.env.DECKPANEL_EXE ?? new URL('../../agent/DeckPanel.Agent/bin/Debug/net8.0-windows10.0.19041.0/DeckPanel.Agent.exe', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1')
function peak(seconds = 2) {
  const r = spawnSync(AGENT_EXE, ['--session-peak', 'VB-Audio Virtual Cable', String(seconds)], { encoding: 'utf8', timeout: 30000 })
  const m = (r.stdout ?? '').match(/PEAK ([\d.]+)/)
  if (!m) fail('не удалось измерить пик на устройстве: ' + (r.stdout ?? '') + (r.stderr ?? ''))
  const v = parseFloat(m[1])
  return v > 0 ? 20 * Math.log10(v) : -120
}
const db = v => `${v.toFixed(1)} дБ`

// ---------------------------------------------------------------- подготовка
const cable = mixer.devices?.find(d => d.flow === 'render' && /VB-Audio Virtual Cable/i.test(d.name) && !/16/.test(d.name))
if (!cable) fail('в списке устройств вывода нет VB-Audio Virtual Cable')
ok(`устройство Audience: «${cable.name}»`)

send({ type: 'set_audience_device', deviceId: '' })
tone = spawn('ffplay', ['-nodisp', '-autoexit', '-loglevel', 'quiet', '-volume', '30', '-f', 'lavfi', '-i', 'sine=frequency=440:duration=75'], { stdio: 'ignore' })
await until(m => m.apps.some(a => a.process.toLowerCase() === 'ffplay'), 15000, 'приложение ffplay в списке')
const app = () => mixer.apps.find(a => a.process.toLowerCase() === 'ffplay')
const channel = app().channel
ok(`тон играет, приложение ffplay в канале «${channel}»`)

// Windows запоминает громкость и mute приложения между запусками: после прошлого прогона ffplay мог стартовать заглушенным
send({ type: 'set_mute', channel, mix: 'creator', muted: false })
send({ type: 'set_volume', channel, mix: 'creator', value: 100 })
await until(m => { const a = m.apps.find(x => x.process.toLowerCase() === 'ffplay'); return a && a.volume === 100 && !a.muted }, 10000, 'громкость ffplay 100% без mute')

// Чужие приложения (браузер с музыкой и т. п.) уводим в канал Aux и глушим его в Audience, чтобы они не искажали измерение.
// Их громкость в Windows при этом не меняется: канал Aux не тронут.
const others = mixer.apps.filter(a => a.process.toLowerCase() !== 'ffplay' && a.channel === channel)
for (const a of others) send({ type: 'assign_app', process: a.process, channel: 'aux' })
send({ type: 'set_mute', channel: 'aux', mix: 'audience', muted: true })
if (others.length) ok(`из измерения исключены: ${others.map(a => a.process).join(', ')}`)
await sleep(1500)

// ---------------------------------------------------------------- проверки
const silent = record()
if (silent > -60) fail(`при выключенном Audience на кабеле уже есть звук: ${db(silent)}`)
ok(`Audience выключен, на кабеле тишина (${db(silent)})`)

send({ type: 'set_audience_device', deviceId: cable.id })
const active = await until(m => m.audience?.active === true, 15000, 'запуск выхода Audience')
ok(`выход запущен: ${active.audience.message}`)
send({ type: 'set_mute', channel, mix: 'audience', muted: false })
send({ type: 'set_volume', channel, mix: 'audience', value: 100 })
await sleep(2500)

const onCable = record()
if (onCable < -50) fail(`Audience включён, но на кабеле тишина: ${db(onCable)}`)
ok(`звук приложения дошёл до кабеля (запись «CABLE Output»): ${db(onCable)}`)
const base = peak()
ok(`пик на входе кабеля при Audience 100%: ${db(base)}`)

send({ type: 'set_volume', channel, mix: 'audience', value: 50 })
await sleep(1500)
const half = peak()
const expectHalf = base + 20 * Math.log10(0.25)   // уровень 50% это амплитуда 0,25: минус 12 дБ
if (Math.abs(half - expectHalf) > 1.5) fail(`Audience 50%: ждали около ${db(expectHalf)}, получили ${db(half)}`)
ok(`Audience 50% даёт ${db(half)} (ожидалось около ${db(expectHalf)})`)

send({ type: 'set_volume', channel, mix: 'creator', value: 40 })
await sleep(1500)
const creator40 = peak()
if (app().volume !== 40) fail(`громкость приложения в Windows ${app().volume}, ждали 40`)
if (Math.abs(creator40 - half) > 1.5) fail(`Creator 40% изменил Audience: было ${db(half)}, стало ${db(creator40)}`)
ok(`Creator 40% (приложение в Windows на ${app().volume}%) не меняет Audience: ${db(creator40)}`)

send({ type: 'set_mute', channel, mix: 'creator', muted: true })
await sleep(1500)
const creatorMuted = peak()
if (app().muted) fail('Creator mute выставил флаг mute: зрители потеряли бы звук')
if (Math.abs(creatorMuted - half) > 1.5) fail(`Creator mute изменил Audience: было ${db(half)}, стало ${db(creatorMuted)}`)
ok(`Creator mute (громкость ${app().volume}%, флаг mute не стоит) не глушит Audience: ${db(creatorMuted)}`)

send({ type: 'set_mute', channel, mix: 'audience', muted: true })
await sleep(1500)
const audienceMuted = peak()
if (audienceMuted > -70) fail(`Audience mute не заглушил кабель: ${db(audienceMuted)}`)
ok(`Audience mute глушит только зрителей: ${db(audienceMuted)}`)

// ---------------------------------------------------------------- возврат в исходное состояние
restore()
await until(m => m.audience && m.audience.enabled === false, 10000, 'выключение Audience')
await sleep(500)
ok('Audience выключен, каналы и привязки приложений возвращены')

console.log('ALL OK')
cleanup()
process.exit(0)
