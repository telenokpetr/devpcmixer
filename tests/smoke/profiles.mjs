// Дымовой тест управления профилями и страницами (Этап 5).
// Запуск: node tests/smoke/profiles.mjs [ws://localhost:4780/ws] [--print]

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

const waitFor = (pred, ms = 6000, what = 'message', fromIndex = 0) => new Promise((resolve, reject) => {
  const hit = inbox.slice(fromIndex).find(pred)
  if (hit) return resolve(hit)
  const t = setTimeout(() => reject(new Error('timeout waiting for ' + what)), ms)
  waiters.push(m => { if (pred(m)) { clearTimeout(t); resolve(m); return true } return false })
})

await new Promise(r => (ws.onopen = r))
send({ type: 'hello', clientName: 'profiles-smoke' })
const snap0 = await waitFor(m => m.type === 'snapshot', 6000, 'initial snapshot')
ok(`initial snapshot: ${snap0.profiles.length} profile(s), active="${snap0.activeProfileId}"`)

const initialProfilesCount = snap0.profiles.length
const origActiveProfileId = snap0.activeProfileId

// 1. Создание нового профиля
let mark = inbox.length
send({ type: 'create_profile', name: 'SmokeProfile_Alpha' })
let snap = await waitFor(m => m.type === 'snapshot' && m.profiles.some(p => p.name === 'SmokeProfile_Alpha'), 4000, 'profile creation', mark)
const createdProf = snap.profiles.find(p => p.name === 'SmokeProfile_Alpha')
if (!createdProf) fail('created profile not found')
if (snap.activeProfileId !== createdProf.id) fail('new profile should become active')
ok(`profile created successfully: id=${createdProf.id}, pages=${createdProf.pages.length}`)

// 2. Переименование профиля
mark = inbox.length
send({ type: 'rename_profile', profileId: createdProf.id, name: 'SmokeProfile_Renamed' })
snap = await waitFor(m => m.type === 'snapshot' && m.profiles.some(p => p.id === createdProf.id && p.name === 'SmokeProfile_Renamed'), 4000, 'profile rename', mark)
ok('profile renamed successfully')

// 3. Дублирование профиля
mark = inbox.length
send({ type: 'duplicate_profile', profileId: createdProf.id })
snap = await waitFor(m => m.type === 'snapshot' && m.profiles.some(p => p.name === 'SmokeProfile_Renamed (копия)'), 4000, 'profile duplicate', mark)
const dupProf = snap.profiles.find(p => p.name === 'SmokeProfile_Renamed (копия)')
if (!dupProf) fail('duplicated profile not found')
ok(`profile duplicated successfully: id=${dupProf.id}`)

// 4. Добавление страницы в дубликат
mark = inbox.length
send({ type: 'create_page', profileId: dupProf.id, name: 'Page_Special' })
snap = await waitFor(m => m.type === 'snapshot' && m.profiles.find(p => p.id === dupProf.id)?.pages.some(pg => pg.name === 'Page_Special'), 4000, 'page creation', mark)
const createdPage = snap.profiles.find(p => p.id === dupProf.id)?.pages.find(pg => pg.name === 'Page_Special')
if (!createdPage) fail('created page not found')
ok(`page created successfully: id=${createdPage.id}`)

// 5. Переименование страницы
mark = inbox.length
send({ type: 'rename_page', pageId: createdPage.id, name: 'Page_SuperSpecial', profileId: dupProf.id })
snap = await waitFor(m => m.type === 'snapshot' && m.profiles.find(p => p.id === dupProf.id)?.pages.some(pg => pg.id === createdPage.id && pg.name === 'Page_SuperSpecial'), 4000, 'page rename', mark)
ok('page renamed successfully')

// 6. Перемещение страницы
mark = inbox.length
send({ type: 'move_page', pageId: createdPage.id, delta: -1, profileId: dupProf.id })
snap = await waitFor(m => m.type === 'snapshot', 4000, 'page move', mark)
ok('page moved successfully')

// 7. Удаление страницы
mark = inbox.length
send({ type: 'delete_page', pageId: createdPage.id, profileId: dupProf.id })
snap = await waitFor(m => m.type === 'snapshot' && !m.profiles.find(p => p.id === dupProf.id)?.pages.some(pg => pg.id === createdPage.id), 4000, 'page delete', mark)
ok('page deleted successfully')

// 8. Удаление дубликата и созданного профиля
mark = inbox.length
send({ type: 'delete_profile', profileId: dupProf.id })
snap = await waitFor(m => m.type === 'snapshot' && !m.profiles.some(p => p.id === dupProf.id), 4000, 'duplicate profile delete', mark)
ok('duplicated profile deleted')

mark = inbox.length
send({ type: 'delete_profile', profileId: createdProf.id })
snap = await waitFor(m => m.type === 'snapshot' && !m.profiles.some(p => p.id === createdProf.id), 4000, 'created profile delete', mark)
ok('created profile deleted')

if (snap.profiles.length !== initialProfilesCount) fail(`expected ${initialProfilesCount} profiles, got ${snap.profiles.length}`)
send({ type: 'set_profile', profileId: origActiveProfileId })

// 9. Проверка граничных условий и ошибок
mark = inbox.length
send({ type: 'delete_page', pageId: 'nope', id: 'e1' })
const err1 = await waitFor(m => m.type === 'error' && m.replyTo === 'e1', 4000, 'delete invalid page error', mark)
if (err1.code !== 'bad_request') fail('expected bad_request error')
ok('invalid delete_page rejected with bad_request')

console.log('ALL OK: Stage 5 profiles and pages smoke test passed')
ws.close()
process.exit(0)
