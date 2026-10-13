import type { ClientMsg, HardwareInfo, MetricDef, Page, Profile, ServerMsg, SnapshotMsg } from './protocol'

export const HISTORY_LENGTH = 60

export type Status = 'idle' | 'connecting' | 'pairing' | 'online' | 'offline'

const LS_HOST = 'deckpanel.host'
const LS_NAME = 'deckpanel.clientName'

function tokenKey(host: string) { return `deckpanel.token.${host}` }

/** Адрес агента по умолчанию: тот хост, с которого загружена панель. */
export function defaultHost(): string {
  try {
    const saved = localStorage.getItem(LS_HOST)
    if (saved) return saved
  } catch { /* приватный режим */ }
  // Dev-сервер Vite проксирует /ws на агент, поэтому его host тоже подходит.
  return location.host
}

export function defaultClientName(): string {
  try { return localStorage.getItem(LS_NAME) ?? '' } catch { return '' }
}

/** Реактивный клиент агента: соединение, сопряжение, снимок состояния. */
export class PanelClient {
  status = $state<Status>('idle')
  host = $state(defaultHost())
  clientName = $state(defaultClientName() || guessClientName())
  agentName = $state('')
  agentVersion = $state('')
  snapshot = $state<SnapshotMsg | null>(null)
  lastError = $state('')
  pairError = $state('')
  latencyMs = $state<number | null>(null)

  // Метрики системы. history хранит последние HISTORY_LENGTH значений по каждой метрике для графиков.
  hardware = $state.raw<HardwareInfo | null>(null)
  catalog = $state.raw<MetricDef[]>([])
  metricWarnings = $state.raw<string[]>([])
  metrics = $state.raw<Record<string, number | null>>({})
  cores = $state.raw<number[]>([])
  history = $state.raw<Record<string, number[]>>({})
  metricsAt = $state(0)

  activeProfile = $derived.by<Profile | null>(() =>
    this.snapshot?.profiles.find(p => p.id === this.snapshot!.activeProfileId) ?? null)
  activePage = $derived.by<Page | null>(() =>
    this.activeProfile?.pages.find(p => p.id === this.snapshot!.activePageId) ?? null)

  private ws: WebSocket | null = null
  private reconnectTimer: number | null = null
  private pingTimer: number | null = null
  private pingSentAt = 0
  private manualClose = false
  private metricsWatchers = 0

  connect(host = this.host) {
    this.disconnect()
    this.manualClose = false
    this.host = host
    try { localStorage.setItem(LS_HOST, host); localStorage.setItem(LS_NAME, this.clientName) } catch { /* ignore */ }

    const scheme = location.protocol === 'https:' ? 'wss' : 'ws'
    this.status = 'connecting'
    this.lastError = ''
    const ws = new WebSocket(`${scheme}://${host}/ws`)
    this.ws = ws

    ws.onopen = () => {
      this.send({ type: 'hello', clientName: this.clientName, token: this.token() ?? undefined })
    }
    ws.onmessage = ev => this.handle(JSON.parse(ev.data) as ServerMsg)
    ws.onerror = () => { this.lastError = 'Не удалось подключиться к агенту' }
    ws.onclose = () => {
      this.stopPing()
      if (this.ws === ws) this.ws = null
      if (this.manualClose) { this.status = 'idle'; return }
      this.status = 'offline'
      this.scheduleReconnect()
    }
  }

  disconnect() {
    this.manualClose = true
    if (this.reconnectTimer) { clearTimeout(this.reconnectTimer); this.reconnectTimer = null }
    this.stopPing()
    this.ws?.close()
    this.ws = null
  }

  pair(pin: string) {
    this.pairError = ''
    this.send({ type: 'pair', pin: pin.trim(), clientName: this.clientName })
  }

  /** Начинает получать метрики. Возвращает функцию отписки, вызывайте её при уходе с экрана. */
  watchMetrics(): () => void {
    if (this.metricsWatchers++ === 0) this.send({ type: 'subscribe', streams: ['metrics'] })
    let released = false
    return () => {
      if (released) return
      released = true
      if (--this.metricsWatchers === 0) this.send({ type: 'unsubscribe', streams: ['metrics'] })
    }
  }

  setPage(pageId: string) { this.send({ type: 'set_page', pageId }) }
  setProfile(profileId: string) { this.send({ type: 'set_profile', profileId }) }

  forgetPairing() {
    try { localStorage.removeItem(tokenKey(this.host)) } catch { /* ignore */ }
  }

  private send(msg: ClientMsg) {
    if (this.ws?.readyState === WebSocket.OPEN) this.ws.send(JSON.stringify(msg))
  }

  private handle(msg: ServerMsg) {
    switch (msg.type) {
      case 'welcome':
        this.agentName = msg.agent.name
        this.agentVersion = msg.agent.version
        this.status = msg.paired ? 'online' : 'pairing'
        if (msg.paired) { this.startPing(); this.resubscribe() }
        break
      case 'paired':
        try { localStorage.setItem(tokenKey(this.host), msg.token) } catch { /* ignore */ }
        this.status = 'online'
        this.startPing()
        this.resubscribe()
        break
      case 'metrics_info':
        this.hardware = msg.hardware
        this.catalog = msg.catalog
        this.metricWarnings = msg.warnings
        break
      case 'metrics': {
        this.metrics = msg.v
        this.cores = msg.cores
        this.metricsAt = msg.t
        const next: Record<string, number[]> = { ...this.history }
        for (const [id, val] of Object.entries(msg.v)) {
          if (val === null || val === undefined) continue
          const arr = next[id] ? [...next[id], val] : [val]
          next[id] = arr.length > HISTORY_LENGTH ? arr.slice(arr.length - HISTORY_LENGTH) : arr
        }
        this.history = next
        break
      }
      case 'snapshot':
        this.snapshot = msg
        break
      case 'state':
        if (this.snapshot) {
          this.snapshot = { ...this.snapshot, activeProfileId: msg.activeProfileId, activePageId: msg.activePageId }
          const p = this.snapshot.profiles.find(x => x.id === msg.activeProfileId)
          if (p) p.activePageId = msg.activePageId
        }
        break
      case 'pong':
        this.latencyMs = Date.now() - this.pingSentAt
        break
      case 'error':
        if (msg.code.startsWith('pin_')) this.pairError = msg.message
        else this.lastError = msg.message
        break
    }
  }

  /** После переподключения подписки на сервере нет, восстанавливаем её. */
  private resubscribe() {
    if (this.metricsWatchers > 0) this.send({ type: 'subscribe', streams: ['metrics'] })
  }

  private token(): string | null {
    try { return localStorage.getItem(tokenKey(this.host)) } catch { return null }
  }

  private scheduleReconnect() {
    if (this.reconnectTimer) return
    this.reconnectTimer = window.setTimeout(() => {
      this.reconnectTimer = null
      if (!this.manualClose) this.connect(this.host)
    }, 2000)
  }

  private startPing() {
    this.stopPing()
    this.pingTimer = window.setInterval(() => {
      this.pingSentAt = Date.now()
      this.send({ type: 'ping' })
    }, 10_000)
  }

  private stopPing() {
    if (this.pingTimer) { clearInterval(this.pingTimer); this.pingTimer = null }
  }
}

function guessClientName(): string {
  const ua = navigator.userAgent
  if (/Android/i.test(ua)) return 'Планшет Android'
  if (/iPad|iPhone/i.test(ua)) return 'iPad'
  return 'Браузер'
}

export const client = new PanelClient()
