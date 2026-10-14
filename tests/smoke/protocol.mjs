// Дымовой тест протокола: hello с loopback → welcome(paired) + snapshot; set_page → state; ping → pong; мусор → error.
const url = process.argv[2] ?? 'ws://localhost:4780/ws'
const ws = new WebSocket(url)
const got = []
const expect = (cond, msg) => { if (!cond) { console.error('FAIL:', msg); process.exit(1) } else console.log('ok:', msg) }

let targetPageId = null

ws.onopen = () => ws.send(JSON.stringify({ type: 'hello', clientName: 'smoke' }))
ws.onmessage = ev => {
  const m = JSON.parse(ev.data)
  got.push(m)
  if (m.type === 'welcome') {
    expect(m.paired === true, 'loopback auto-paired')
    expect(m.agent?.version, 'agent version ' + m.agent.version)
  }
  if (m.type === 'snapshot') {
    expect(m.profiles.length === 1 && m.profiles[0].pages.length === 2, 'snapshot: 1 profile, 2 pages')
    expect(m.channels.length === 7, 'snapshot: 7 channels')
    targetPageId = m.profiles[0].pages.find(p => p.id !== m.activePageId)?.id ?? m.profiles[0].pages[1].id
    ws.send(JSON.stringify({ type: 'set_page', pageId: targetPageId }))
    ws.send(JSON.stringify({ type: 'ping' }))
    ws.send(JSON.stringify({ type: 'set_page', pageId: 'nope', id: 'r1' }))
    ws.send('not json')
  }
  if (m.type === 'state') expect(m.activePageId === targetPageId, 'state after set_page')
  if (m.type === 'pong') expect(typeof m.t === 'number', 'pong')
  if (m.type === 'error') expect(['not_found', 'bad_json'].includes(m.code), 'error ' + m.code + (m.replyTo ? ' replyTo=' + m.replyTo : ''))
  const types = got.map(x => x.type)
  if (types.includes('state') && types.includes('pong') && types.filter(t => t === 'error').length === 2) {
    console.log('ALL OK'); ws.close(); process.exit(0)
  }
}
ws.onerror = e => { console.error('ws error', e.message); process.exit(1) }
setTimeout(() => { console.error('timeout; got', got.map(x => x.type)); process.exit(1) }, 5000)
