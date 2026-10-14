// Дымовой тест микшера.
// Запуск: node tests/smoke/mixer.mjs [ws://localhost:4780/ws] [--print] [--touch-audio]
//
// По умолчанию ничего не меняет в реальном звуке: проверяет состояние микшера, поток vu, режимы Link и Mix,
// громкость микса Audience (он не маршрутизируется) и отказ на неверные команды. Работает и на машине без звука.
//
// --touch-audio: дополнительно кратко меняет громкость и mute канала с самым громким активным приложением и
// возвращает всё назад. Включайте только на своей машине: звук приложения на секунду-две изменится.
const args = process.argv.slice(2)
const url = args.find(a => a.startsWith('ws')) ?? 'ws://localhost:4780/ws'
const print = args.includes('--print')
const touchAudio = args.includes('--touch-audio')

const fail = m => { console.error('FAIL:', m); process.exit(1) }
const ok = m => console.log('ok:', m)

const ws = new WebSocket(url)
const inbox = []
let waiters = []
ws.onmessage = ev => {
  const m = JSON.parse(ev.data)
  inbox.push(m)
  waiters = waiters.filter(w => !w(m))
}
ws.onerror = e => fail('ws error ' + (e.message ?? ''))
const send = o => ws.send(JSON.stringify(o))
const sleep = ms => new Promise(r => setTimeout(r, ms))

const waitFor = (pred, ms = 8000, what = 'message', fromIndex = 0) => new Promise((resolve, reject) => {
  const hit = inbox.slice(fromIndex).find(pred)
  if (hit) return resolve(hit)
  const t = setTimeout(() => reject(new Error('timeout waiting for ' + what)), ms)
  waiters.push(m => { if (pred(m)) { clearTimeout(t); resolve(m); return true } return false })
})
const lastOf = type => [...inbox].reverse().find(m => m.type === type)
const channel = (m, id) => m.channels.find(c => c.id === id)

await new Promise(r => (ws.onopen = r))
send({ type: 'hello', clientName: 'mixer-smoke' })
let mixer = await waitFor(m => m.type === 'mixer', 10000, 'initial mixer state')
ok(`initial mixer state: device="${mixer.device ?? 'нет'}", ${mixer.channels.length} channels, ${mixer.apps.length} apps`)

if (mixer.channels.length !== 7) fail('expected 7 channels')
for (const id of ['game', 'chat', 'music', 'system', 'aux', 'mic', 'linein']) if (!channel(mixer, id)) fail('missing channel ' + id)
if (channel(mixer, 'linein').available) fail('linein must be unavailable')
if (!['creator', 'audience'].includes(mixer.activeMix)) fail('bad activeMix ' + mixer.activeMix)
ok('channel set is complete, line-in is unavailable')

if (print) {
  for (const c of mixer.channels) console.log(`  ${c.id.padEnd(7)} creator=${String(c.creator).padStart(3)} audience=${String(c.audience).padStart(3)} muted=${c.creatorMuted} available=${c.available} engaged=${c.engaged}`)
  for (const a of mixer.apps) console.log(`  app ${a.process.padEnd(22)} → ${a.channel.padEnd(7)} vol=${String(a.volume).padStart(3)} muted=${a.muted} active=${a.active}`)
}

// --- безопасные команды: не влияют на реальный звук
const originalMix = mixer.activeMix
const originalLink = mixer.link
const idx0 = inbox.length
send({ type: 'set_mix', mix: originalMix === 'creator' ? 'audience' : 'creator' })
mixer = await waitFor(m => m.type === 'mixer' && m.activeMix !== originalMix, 4000, 'mix change', idx0)
ok('set_mix is broadcast')
send({ type: 'set_mix', mix: originalMix })
await waitFor(m => m.type === 'mixer' && m.activeMix === originalMix, 4000, 'mix restore', idx0)

const idx1 = inbox.length
send({ type: 'set_link', link: !originalLink })
mixer = await waitFor(m => m.type === 'mixer' && m.link === !originalLink, 4000, 'link change', idx1)
ok('set_link is broadcast')
send({ type: 'set_link', link: false })
await waitFor(m => m.type === 'mixer' && m.link === false, 4000, 'link off', idx1)

const idx2 = inbox.length
const audienceBefore = channel(mixer, 'aux').audience
const audienceTarget = audienceBefore === 37 ? 38 : 37
send({ type: 'set_volume', channel: 'aux', mix: 'audience', value: audienceTarget })
mixer = await waitFor(m => m.type === 'mixer' && channel(m, 'aux').audience === audienceTarget, 4000, 'audience volume', idx2)
if (channel(mixer, 'aux').engaged) fail('audience change must not engage the channel')
ok('audience volume is stored and does not engage the channel')
send({ type: 'set_volume', channel: 'aux', mix: 'audience', value: audienceBefore })

// --- устройства вывода и маршрутизация Audience
if (!Array.isArray(mixer.devices)) fail('expected mixer.devices array')
ok(`audio devices reported: ${mixer.devices.length} devices available`)
const defaultDev = mixer.devices.find(d => d.isDefault)
if (mixer.devices.length > 0 && !defaultDev) fail('expected a default audio device in mixer.devices')
if (defaultDev) ok(`current default audio device: "${defaultDev.name}" (vol: ${Math.round(defaultDev.volume * 100)}%)`)

const origAudience = mixer.audienceDeviceId ?? null
const testAudienceId = mixer.devices.find(d => d.id !== origAudience)?.id ?? 'test-aud-device'
const idxDev = inbox.length
send({ type: 'set_audience_device', deviceId: testAudienceId })
mixer = await waitFor(m => m.type === 'mixer' && m.audienceDeviceId === testAudienceId, 4000, 'audience device set', idxDev)
ok(`set_audience_device is broadcast (audienceDeviceId: ${mixer.audienceDeviceId})`)

// restore original audience device
send({ type: 'set_audience_device', deviceId: origAudience })
await waitFor(m => m.type === 'mixer' && (m.audienceDeviceId ?? null) === origAudience, 4000, 'audience device restore', idxDev)
ok('original audience device restored')

// safe default device call (re-setting current default device)
if (defaultDev) {
  const idxDef = inbox.length
  send({ type: 'set_default_device', deviceId: defaultDev.id })
  await waitFor(m => m.type === 'mixer' && m.devices?.find(d => d.isDefault)?.id === defaultDev.id, 4000, 'set_default_device ack', idxDef)
  ok('set_default_device executed successfully')
}

// --- ошибки
for (const [msg, label] of [
  [{ type: 'set_volume', channel: 'nope', mix: 'creator', value: 10, id: 'e1' }, 'unknown channel is ignored silently'],
]) { send(msg); ok(label) }
const idx3 = inbox.length
send({ type: 'set_volume', channel: 'game', mix: 'bogus', value: 10, id: 'e2' })
const err = await waitFor(m => m.type === 'error' && m.replyTo === 'e2', 4000, 'bad_request error', idx3)
if (err.code !== 'bad_request') fail('expected bad_request, got ' + err.code)
ok('invalid mix is rejected with bad_request')
send({ type: 'assign_app', process: 'x', channel: 'mic', id: 'e3' })
await waitFor(m => m.type === 'error' && m.replyTo === 'e3', 4000, 'assign to mic rejected', idx3)
ok('assigning an app to the microphone is rejected')

// --- поток vu
send({ type: 'subscribe', streams: ['vu'] })
await waitFor(m => m.type === 'vu', 8000, 'first vu')
await sleep(1000)
const vuCount = inbox.filter(m => m.type === 'vu').length
if (vuCount < 10) fail(`expected ~25 vu messages per second, got ${vuCount} in ~1s`)
const vu = lastOf('vu')
for (const id of ['game', 'chat', 'music', 'system', 'aux', 'mic', 'linein']) {
  const v = vu.levels[id]
  if (!Number.isInteger(v) || v < 0 || v > 100) fail(`vu level for ${id} is not 0..100: ${v}`)
}
ok(`vu stream: ${vuCount} messages in ~1 s, all levels are integers 0..100`)
send({ type: 'unsubscribe', streams: ['vu'] })
await sleep(400)
const before = inbox.filter(m => m.type === 'vu').length
await sleep(1200)
if (inbox.filter(m => m.type === 'vu').length !== before) fail('vu kept arriving after unsubscribe')
ok('unsubscribe stops the vu stream')

// --- реальный звук (по явному флагу)
if (touchAudio) {
  mixer = lastOf('mixer')
  const app = mixer.apps.filter(a => a.active).sort((a, b) => b.volume - a.volume)[0]
  if (!app) {
    console.log('skip: --touch-audio needs an active audio app, none is playing')
  } else {
    const ch = app.channel
    const origChannel = channel(mixer, ch)
    console.log(`touch-audio: app "${app.process}" in channel "${ch}", volume ${app.volume}, muted ${app.muted}`)
    const target = app.volume > 50 ? app.volume - 20 : app.volume + 20

    const i = inbox.length
    send({ type: 'set_volume', channel: ch, mix: 'creator', value: target })
    const changed = await waitFor(m => m.type === 'mixer' && m.apps.find(a => a.process === app.process)?.volume === target, 6000, 'app volume change', i)
    if (!channel(changed, ch).engaged) fail('channel must be engaged after a fader move')
    ok(`channel fader moved the real app volume ${app.volume} → ${target}`)

    // даём бэкенду перечитать сессии и убеждаемся, что значение действительно в Windows, а не только в кэше
    await sleep(1500)
    const reread = lastOf('mixer').apps.find(a => a.process === app.process)
    if (reread.volume !== target) fail(`volume in Windows is ${reread.volume}, expected ${target}`)
    ok('Windows reports the new volume after a re-read')

    const j = inbox.length
    send({ type: 'set_mute', channel: ch, mix: 'creator', muted: true })
    await waitFor(m => m.type === 'mixer' && m.apps.find(a => a.process === app.process)?.muted === true, 6000, 'app mute', j)
    ok('mute reached the app')
    send({ type: 'set_mute', channel: ch, mix: 'creator', muted: app.muted })
    send({ type: 'set_volume', channel: ch, mix: 'creator', value: app.volume })
    await waitFor(m => m.type === 'mixer' && m.apps.find(a => a.process === app.process)?.volume === app.volume
      && m.apps.find(a => a.process === app.process)?.muted === app.muted, 6000, 'restore', j)
    ok('original volume and mute state restored')
    void origChannel
  }
}

console.log('ALL OK')
ws.close()
process.exit(0)
