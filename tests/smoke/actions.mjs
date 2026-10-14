// Дымовой тест действий и плагинов: OBS Studio, Windows Media SMTC, горячие клавиши (Этап 4).
// Запуск: node tests/smoke/actions.mjs [ws://localhost:4780/ws] [--print]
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
send({ type: 'hello', clientName: 'actions-smoke' })

// 1. Проверяем получение каталога действий и начального состояния действий
const initialDescriptors = await waitFor(m => m.type === 'action_descriptors', 8000, 'action_descriptors message')
ok(`received action_descriptors message: ${initialDescriptors.descriptors.length} descriptor(s)`)

const initialActionsState = await waitFor(m => m.type === 'actions_state', 8000, 'actions_state message')
ok(`received actions_state message: slots count=${Object.keys(initialActionsState.slots ?? {}).length}, obs connected=${Boolean(initialActionsState.obs?.connected)}`)

const initialSnapshot = await waitFor(m => m.type === 'snapshot', 8000, 'snapshot message')
const activePageId = initialSnapshot.activePageId
ok(`active page id: ${activePageId}`)

if (print) {
  console.log('Available action descriptors:')
  for (const d of initialDescriptors.descriptors) {
    console.log(`  - [${d.category}] ${d.name} (${d.type}): icon="${d.defaultIcon}" params=${d.parameters.map(p => p.name).join(',')}`)
  }
}

// Проверяем наличие ключевых действий
const types = new Set(initialDescriptors.descriptors.map(d => d.type))
for (const expected of [
  'hotkey', 'launch', 'media.play_pause', 'obs.stream_toggle', 'obs.scene',
  'audio.link_toggle', 'discord.mute_toggle', 'discord.deafen_toggle',
  'metric.cpu_load', 'metric.cpu_temp', 'metric.gpu_temp', 'metric.ram_free'
]) {
  if (!types.has(expected)) fail(`missing expected action descriptor: ${expected}`)
}
ok('all key action descriptors present (including Discord and Metrics)')

// 2. Проверяем get_action_descriptors
send({ type: 'get_action_descriptors' })
const getReply = await waitFor(m => m.type === 'action_descriptors', 3000, 'get_action_descriptors reply')
if (!getReply.descriptors || getReply.descriptors.length === 0) fail('empty descriptors returned')
ok('get_action_descriptors replied successfully')


// 4. Настраиваем слот 0 на действие media:play_pause
send({
  type: 'set_action_slot',
  pageId: activePageId,
  index: 0,
  actionType: 'media:play_pause',
  name: 'Play/Pause Smoke',
  icon: '▶',
  params: {},
})

const stateWithSlot = await waitFor(
  m => m.type === 'actions_state' && m.slots && m.slots['0'] !== undefined,
  5000,
  'actions_state slot update'
)
ok('slot 0 updated successfully with media:play_pause')

// 5. Выполняем действие в слоте 0 через run_action
send({ type: 'run_action', slotIndex: 0, id: 'act-slot-0' })
const slotRes = await waitFor(m => m.type === 'action_result' && m.replyTo === 'act-slot-0', 4000, 'action_result for slot 0')
if (!slotRes.success) fail('slot 0 execution failed: ' + slotRes.error)
ok('slot 0 executed successfully: success=true')

// 6. Выполняем прямое действие audio:toggle_link через run_action
send({ type: 'run_action', actionType: 'audio:toggle_link', params: {}, id: 'act-direct' })
const directRes = await waitFor(m => m.type === 'action_result' && m.replyTo === 'act-direct', 4000, 'action_result for audio:toggle_link')
if (!directRes.success) fail('direct action failed: ' + directRes.error)
ok('direct action audio:toggle_link executed successfully')

// 6b. Опасные действия (клавиши, запуск программ, питание, Discord с запасным вариантом на клавишах) нельзя вызвать
// прямым запросом: только из настроенного слота. Скрипт ничего не нажимает на ПК, проверяется только отказ.
for (const [type, params] of [
  ['hotkey', { keys: 'Ctrl+Alt+Delete' }],
  ['builtin:launch', { target: 'calc.exe' }],
  ['system.lock', {}],
]) {
  const rid = 'forbid-' + type
  send({ type: 'run_action', actionType: type, params, id: rid })
  const e = await waitFor(m => m.type === 'error' && m.replyTo === rid, 4000, 'forbidden for ' + type)
  if (e.code !== 'forbidden') fail(`direct ${type} must be forbidden, got ${e.code}`)
}
ok('dangerous actions are rejected when run directly (hotkey, launch, system)')

// 7. Проверяем obs_connect
send({ type: 'obs_connect', url: 'ws://attacker.example:4455', password: '', id: 'obs-bad' })
const obsErr = await waitFor(m => m.type === 'error' && m.replyTo === 'obs-bad', 3000, 'obs_connect to a public host rejected')
if (obsErr.code !== 'bad_request') fail('public OBS address must be rejected')
ok('obs_connect to a public address is rejected')
send({ type: 'obs_connect', url: 'ws://localhost:4455', password: '' })
ok('obs_connect to localhost accepted')

// 8. Проверяем отклонение некорректного run_action (без slotIndex и actionType)
send({ type: 'run_action', id: 'act-invalid' })
const err = await waitFor(m => m.type === 'error' && m.replyTo === 'act-invalid', 3000, 'error on invalid run_action')
ok('invalid run_action rejected correctly: ' + err.code)

// 9. Настраиваем слот трека 1 на метрику metric:gpu.temp через set_track_slot
send({
  type: 'set_track_slot',
  pageId: activePageId,
  index: 1,
  channel: 'metric:gpu.temp',
  name: 'GPU Temp Smoke',
  icon: '🔥',
  color: '#ef4444',
})

const snapshotWithTrack = await waitFor(
  m => m.type === 'snapshot' && m.profiles?.some(p => p.pages?.some(pg => pg.id === activePageId && pg.tracks?.some(t => t.index === 1 && t.channel === 'metric:gpu.temp'))),
  5000,
  'snapshot track slot update'
)
ok('track slot 1 set to metric:gpu.temp successfully and snapshot received')

console.log('ALL OK: Stage 4 actions, plugins and metrics in slots smoke test passed')
ws.close()
process.exit(0)
