// Дымовой тест сопряжения с не-loopback адреса: welcome(paired=false) → неверный PIN → верный PIN → токен → повторный hello с токеном.
const [,, host, pin] = process.argv
if (!host || !pin) { console.error('usage: node ws-pair.mjs <lan-ip:port> <pin>'); process.exit(2) }
const ok = (c, m) => { if (!c) { console.error('FAIL:', m); process.exit(1) } console.log('ok:', m) }

function session(onOpen, onMsg) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(`ws://${host}/ws`)
    ws.onopen = () => onOpen(ws)
    ws.onmessage = ev => onMsg(ws, JSON.parse(ev.data), resolve)
    ws.onerror = () => reject(new Error('ws error'))
    setTimeout(() => reject(new Error('timeout')), 5000)
  })
}

let token
await session(
  ws => ws.send(JSON.stringify({ type: 'hello', clientName: 'pair-test' })),
  (ws, m, done) => {
    if (m.type === 'welcome') {
      ok(m.paired === false, 'remote address requires pairing')
      ws.send(JSON.stringify({ type: 'get_snapshot', id: 'q' }))
    }
    if (m.type === 'error' && m.code === 'unauthorized') {
      ok(m.replyTo === 'q', 'unauthorized before pairing')
      ws.send(JSON.stringify({ type: 'pair', pin: pin === '000000' ? '111111' : '000000', clientName: 'pair-test' }))
    }
    if (m.type === 'error' && m.code === 'pin_invalid') {
      ok(true, 'wrong pin rejected')
      ws.send(JSON.stringify({ type: 'pair', pin, clientName: 'pair-test' }))
    }
    if (m.type === 'paired') { ok(m.token.length > 20, 'paired, token received'); token = m.token }
    if (m.type === 'snapshot' && token) { ok(true, 'snapshot after pairing'); ws.close(); done() }
  })

await session(
  ws => ws.send(JSON.stringify({ type: 'hello', clientName: 'pair-test', token })),
  (ws, m, done) => {
    if (m.type === 'welcome') ok(m.paired === true && m.deviceId, 'reconnect with token is paired, device ' + m.deviceId)
    if (m.type === 'snapshot') { ws.close(); done() }
  })

await session(
  ws => ws.send(JSON.stringify({ type: 'hello', clientName: 'pair-test', token: 'bogus' })),
  (ws, m, done) => {
    if (m.type === 'welcome') { ok(m.paired === false, 'bogus token not paired'); ws.close(); done() }
  })

console.log('ALL OK')
process.exit(0)
