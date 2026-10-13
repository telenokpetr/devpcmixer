// Дымовой тест потока метрик.
// Запуск: node tests/smoke/metrics.mjs [ws://localhost:4780/ws] [--print]
// Проверяет: unauthorized без hello не нужен (loopback доверенный), subscribe → metrics_info + >=2 замеров,
// unsubscribe останавливает поток, неизвестный поток даёт ошибку, повторный subscribe не дублирует info.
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
const count = type => inbox.filter(m => m.type === type).length
const sleep = ms => new Promise(r => setTimeout(r, ms))

await new Promise(r => (ws.onopen = r))
send({ type: 'hello', clientName: 'metrics-smoke' })
await waitFor(m => m.type === 'snapshot', 8000, 'snapshot')
ok('connected and authenticated')

send({ type: 'subscribe', streams: ['nope'], id: 's0' })
const err = await waitFor(m => m.type === 'error' && m.code === 'unknown_stream', 3000, 'unknown_stream error')
ok('unknown stream rejected: ' + err.message)

send({ type: 'subscribe', streams: ['metrics'] })
const info = await waitFor(m => m.type === 'metrics_info', 15000, 'metrics_info')
if (!info.hardware || !Array.isArray(info.catalog) || info.catalog.length < 10) fail('metrics_info is incomplete')
ok(`metrics_info: cpu="${info.hardware.cpuName ?? '-'}" gpu="${info.hardware.gpuName ?? '-'}" ram=${info.hardware.ramTotalGb} GB, ${info.catalog.length} metrics, drives=${info.hardware.drives.map(d => d.letter).join(',')}`)
if (info.warnings?.length) console.log('note:', info.warnings.join(' | '))

await waitFor(m => m.type === 'metrics', 15000, 'first metrics')
await waitFor(m => m.type === 'metrics' && m.t !== inbox.find(x => x.type === 'metrics').t, 15000, 'second metrics')
ok('received at least two metrics samples')

const last = [...inbox].reverse().find(m => m.type === 'metrics')
const ram = last.v['ram.load']
if (typeof ram !== 'number' || ram < 0 || ram > 100) fail('ram.load is not a percentage: ' + ram)
ok('ram.load = ' + ram + '%')
for (const d of info.hardware.drives) {
  const used = last.v['disk.used.' + d.letter]
  if (typeof used !== 'number' || used < 0 || used > 100) fail(`disk.used.${d.letter} is not a percentage: ${used}`)
}
ok('drive usage is within 0..100 for ' + info.hardware.drives.length + ' drive(s)')

if (print) {
  console.log('\nlive values:')
  for (const def of info.catalog) {
    const v = last.v[def.id]
    console.log(`  ${def.id.padEnd(16)} ${def.label.padEnd(18)} ${v === null || v === undefined ? '—' : v + ' ' + def.unit}`)
  }
  console.log('  cores:', last.cores.join(', '))
}

send({ type: 'subscribe', streams: ['metrics'] })
await sleep(300)
if (count('metrics_info') !== 1) fail('repeat subscribe must not resend metrics_info')
ok('repeat subscribe is idempotent')

send({ type: 'unsubscribe', streams: ['metrics'] })
await sleep(400)
const before = count('metrics')
await sleep(2500)
if (count('metrics') !== before) fail('metrics kept arriving after unsubscribe')
ok('unsubscribe stops the stream')

console.log('ALL OK')
ws.close()
process.exit(0)
