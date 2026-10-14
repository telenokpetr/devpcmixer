// Дымовой тест управления мониторами и профилями дисплеев (Этап 3).
// Запуск: node tests/smoke/monitors.mjs [ws://localhost:4780/ws] [--print]
const args = process.argv.slice(2)
const url = args.find(a => a.startsWith('ws')) ?? 'ws://localhost:4780/ws'
const print = args.includes('--print')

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
const waitFor = (pred, ms = 8000, what = 'message') => new Promise((resolve, reject) => {
  const hit = inbox.find(pred)
  if (hit) return resolve(hit)
  const t = setTimeout(() => reject(new Error('timeout waiting for ' + what)), ms)
  waiters.push(m => { if (pred(m)) { clearTimeout(t); resolve(m); return true } return false })
})

await new Promise(r => (ws.onopen = r))
send({ type: 'hello', clientName: 'monitors-smoke' })

const initialMonitors = await waitFor(m => m.type === 'monitors', 8000, 'monitors message')
ok(`received monitors message: ${initialMonitors.monitors.length} monitor(s), topology="${initialMonitors.currentTopology ?? '-'}", profiles=${initialMonitors.profiles.length}`)

if (print) {
  for (const mon of initialMonitors.monitors) {
    console.log(`  - ${mon.name} (${mon.id}): brightness=${mon.brightness ?? '-'} contrast=${mon.contrast ?? '-'} caps=[${mon.supportedCapabilities.join(', ')}]`)
  }
}

// 1. Проверяем get_monitors
inbox.length = 0
send({ type: 'get_monitors' })
const getReply = await waitFor(m => m.type === 'monitors', 3000, 'get_monitors reply')
ok('get_monitors replied successfully')

// 2. Проверяем отклонение неверной топологии
send({ type: 'set_display_topology', topology: 'invalid_mode', id: 't0' })
const err = await waitFor(m => m.type === 'error' && m.replyTo === 't0', 3000, 'error on invalid topology')
ok('invalid topology rejected: ' + err.code)

// 3. Проверяем сохранение и удаление профиля дисплеев
const profileName = 'SmokeProfile_' + Date.now()
send({ type: 'save_display_profile', name: profileName })
const withProfile = await waitFor(m => m.type === 'monitors' && m.profiles.some(p => p.name === profileName), 5000, 'profile saved')
ok('profile saved: ' + profileName)

const saved = withProfile.profiles.find(p => p.name === profileName)
send({ type: 'delete_display_profile', profileId: saved.id })
await waitFor(m => m.type === 'monitors' && !m.profiles.some(p => p.name === profileName), 5000, 'profile deleted')
ok('profile deleted: ' + profileName)

// 4. Если есть мониторы с поддержкой яркости, отправляем проверку set_brightness
const brightMon = initialMonitors.monitors.find(m => m.supportedCapabilities.includes('brightness'))
if (brightMon) {
  send({ type: 'set_brightness', monitorId: brightMon.id, value: brightMon.brightness ?? 50 })
  ok(`set_brightness sent for monitor "${brightMon.name}"`)
}

console.log('ALL OK: Stage 3 monitors smoke test passed')
ws.close()
process.exit(0)
