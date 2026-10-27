import type {
  AssistantMsg,
  ScheduleMsg,
  AgentSettingsMsg,
  InternetState,
  ActionDescriptor,
  ActionSlotState,
  ActionsStateMsg,
  ChannelState,
  ClientMsg,
  DisplayMonitor,
  DisplayProfile,
  HardwareInfo,
  MediaState,
  MetricDef,
  MixName,
  MixerMsg,
  MonitorsMsg,
  PairInfoMsg,
  UpdateMsg,
  ToolsMsg,
  MicMsg,
  MicConfig,
  MicMeters,
  HotkeyDraft,
  MonitorsNotice,
  ObsState,
  Page,
  Profile,
  ServerMsg,
  WeatherMsg,
  SnapshotMsg,
} from './protocol'

import { VolumeSync } from './volumeSync'
import { design } from './design.svelte'
import { processKey } from './format'

export const HISTORY_LENGTH = 60

/** Как быстро падает индикатор уровня после пика, в пунктах шкалы на одно сообщение (25 в секунду). */
const VU_DECAY = 5
/** Интервал отправки громкости при движении фейдера. */
const VOLUME_SEND_MS = 40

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

/** Реактивный клиент агента: соединение, подключение по PIN, снимок состояния. */
export class PanelClient {
  status = $state<Status>('idle')
  host = $state(defaultHost())
  clientName = $state(defaultClientName() || guessClientName())
  agentName = $state('')
  agentVersion = $state('')
  snapshot = $state<SnapshotMsg | null>(null)
  lastError = $state('')
  pairError = $state('')
  pinLocked = $state(false)
  latencyMs = $state<number | null>(null)

  // Метрики системы. history хранит последние HISTORY_LENGTH значений по каждой метрике для графиков.
  hardware = $state.raw<HardwareInfo | null>(null)
  catalog = $state.raw<MetricDef[]>([])
  metricWarnings = $state.raw<string[]>([])
  metrics = $state.raw<Record<string, number | null>>({})
  cores = $state.raw<number[]>([])
  history = $state.raw<Record<string, number[]>>({})
  metricsAt = $state(0)
  weather = $state.raw<WeatherMsg | null>(null)
  settings = $state.raw<AgentSettingsMsg | null>(null)
  internet = $state.raw<InternetState | null>(null)

  // Микшер с локальной громкостью до подтверждения от агента.
  mixer = $state.raw<MixerMsg | null>(null)
  vu = $state.raw<Record<string, number>>({})
  /** PIN и адреса для подключения ещё одного устройства (приходит по запросу requestPairInfo) */
  pairInfo = $state<PairInfoMsg | null>(null)
  /** Автообновление агента: найденная версия и статус */
  update = $state<UpdateMsg | null>(null)
  assistant = $state.raw<AssistantMsg | null>(null)
  schedule = $state.raw<ScheduleMsg | null>(null)
  assistantAt = $state(0)
  /** Скрипты, автокликер и горячие клавиши */
  tools = $state<ToolsMsg | null>(null)
  /** Обработка микрофона: настройки и состояние; уровни приходят отдельным потоком */
  mic = $state<MicMsg | null>(null)
  micMeters = $state<MicMeters | null>(null)
  private volumeSync = new VolumeSync()
  private volumeTimers = new Map<string, { timer: number; target: string; pending: ClientMsg | null }>()
  private vuWatchers = 0

  // Мониторы и профили дисплеев
  monitors = $state.raw<DisplayMonitor[]>([])
  /** Приложение → монитор, на который переносятся его окна */
  appMonitors = $state.raw<Record<string, string>>({})
  /** Приложения, для которых мышь запирается на их мониторе, пока они активны */
  appMouseLock = $state.raw<string[]>([])
  monitorsNotice = $state.raw<MonitorsNotice | null>(null)
  displayProfiles = $state.raw<DisplayProfile[]>([])
  imagePresets = $state.raw<{ id: string; name: string }[]>([])
  linkBrightness = $state(false)
  activeDisplayProfileId = $state.raw<string | null>(null)
  currentTopology = $state.raw<string | null>(null)
  private monitorTimers = new Map<string, { timer: number; pending: number | null }>()

  // Действия, плагины и динамическое состояние слотов
  actionDescriptors = $state.raw<ActionDescriptor[]>([])
  actionsState = $state.raw<ActionsStateMsg | null>(null)
  media = $derived(this.actionsState?.media ?? null)
  obs = $derived(this.actionsState?.obs ?? null)
  discord = $derived(this.actionsState?.discord ?? null)

  // Устройства вывода звука
  devices = $derived(this.mixer?.devices ?? [])
  audienceDeviceId = $derived(this.mixer?.audienceDeviceId ?? null)
  audience = $derived(this.mixer?.audience ?? null)
  audienceDevice = $derived(this.devices.find(d => d.id === this.audienceDeviceId) ?? null)
  defaultDevice = $derived(this.devices.find(d => d.flow === 'render' && d.isDefault) ?? null)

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
      if (this.ws !== ws) return
      this.clearVolumes()
      this.stopPing()
      if (this.ws === ws) this.ws = null
      if (this.manualClose) { this.status = 'idle'; return }
      this.status = 'offline'
      this.scheduleReconnect()
    }
  }

  disconnect() {
    this.manualClose = true
    this.clearVolumes()
    if (this.reconnectTimer) { clearTimeout(this.reconnectTimer); this.reconnectTimer = null }
    this.stopPing()
    this.ws?.close()
    this.ws = null
  }

  pair(pin: string) {
    this.pairError = ''
    this.pinLocked = false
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

  /** Начинает получать уровни сигнала (25 раз в секунду). Возвращает функцию отписки. */
  watchVu(): () => void {
    if (this.vuWatchers++ === 0) this.send({ type: 'subscribe', streams: ['vu'] })
    let released = false
    return () => {
      if (released) return
      released = true
      if (--this.vuWatchers === 0) {
        this.send({ type: 'unsubscribe', streams: ['vu'] })
        this.vu = {}
      }
    }
  }

  channelState(id: string): ChannelState | undefined {
    return this.mixer?.channels.find(c => c.id === id)
  }

  /** Фейдер начали тянуть: пока тянем, эхо от агента не должно дёргать ползунок. */
  beginDrag(channel: string) { this.volumeSync.begin(channel) }

  endDrag(channel: string) {
    this.volumeSync.end(channel)
    this.flushVolume(channel)
  }

  /** Громкость канала. Интерфейс обновляется сразу, на агент уходит не чаще раза в VOLUME_SEND_MS. */
  setVolume(channel: string, mix: MixName, value: number) {
    const v = Math.round(Math.min(100, Math.max(0, value)))
    this.patchChannel(channel, mix === 'creator' ? { creator: v } : { audience: v })

    const key = `${channel}:${mix}`
    this.volumeSync.set(key, channel, v)
    this.queueVolume(key, channel, { type: 'set_volume', channel, mix, value: v })
  }

  private queueVolume(key: string, target: string, message: ClientMsg) {
    const slot = this.volumeTimers.get(key)
    if (slot) { slot.pending = message; return }

    this.send(message)
    const entry = { target, pending: null as ClientMsg | null, timer: 0 }
    const tick = () => {
      if (entry.pending === null) { this.volumeTimers.delete(key); return }
      const next = entry.pending
      entry.pending = null
      this.send(next)
      entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    }
    entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    this.volumeTimers.set(key, entry)
  }

  private flushVolume(channel: string) {
    for (const [key, slot] of [...this.volumeTimers]) {
      if (slot.target !== channel) continue
      clearTimeout(slot.timer)
      this.volumeTimers.delete(key)
      if (slot.pending !== null) {
        this.send(slot.pending)
      }
    }
  }

  private clearVolumes() {
    for (const slot of this.volumeTimers.values()) clearTimeout(slot.timer)
    this.volumeTimers.clear()
    this.volumeSync.clear()
  }

  setMute(channel: string, mix: MixName, muted: boolean) {
    this.patchChannel(channel, mix === 'creator' ? { creatorMuted: muted } : { audienceMuted: muted })
    this.send({ type: 'set_mute', channel, mix, muted })
  }

  setMix(mix: MixName) {
    if (this.mixer) this.mixer = { ...this.mixer, activeMix: mix }
    this.send({ type: 'set_mix', mix })
  }

  setLink(link: boolean) {
    if (this.mixer) this.mixer = { ...this.mixer, link }
    this.send({ type: 'set_link', link })
  }

  setMuteAll(muted: boolean) {
    if (this.mixer) this.mixer = { ...this.mixer, muteAll: muted }
    this.send({ type: 'set_mute_all', muted })
  }

  assignApp(process: string, channel: string) {
    if (this.mixer) this.mixer = { ...this.mixer, apps: this.mixer.apps.map(a => a.process === process ? { ...a, channel } : a) }
    this.send({ type: 'assign_app', process, channel })
  }

  requestPairInfo() {
    this.pairInfo = null
    this.send({ type: 'get_pair_info' })
  }

  /** Своя громкость или mute приложения; reset возвращает его под управление канала */
  setApp(process: string, patch: { volume?: number; muted?: boolean; reset?: boolean }) {
    const target = `app:${processKey(process)}`
    if (patch.reset) { this.flushVolume(target); this.volumeSync.forget(target) }
    if (patch.volume !== undefined) {
      patch = { ...patch, volume: Math.round(Math.max(0, Math.min(100, patch.volume))) }
      this.volumeSync.set(target, target, patch.volume!)
    }
    if (this.mixer) {
      this.mixer = {
        ...this.mixer,
        apps: this.mixer.apps.map(a => a.process !== process ? a
          : patch.reset ? { ...a, custom: false }
          : { ...a, custom: true, volume: patch.volume ?? a.volume, muted: patch.muted ?? a.muted }),
      }
    }
    if (patch.volume !== undefined && patch.muted === undefined && !patch.reset) {
      this.queueVolume(target, target, { type: 'set_app', process, ...patch })
    } else this.send({ type: 'set_app', process, ...patch })
  }

  private patchChannel(channel: string, patch: Partial<ChannelState>) {
    if (!this.mixer) return
    this.mixer = { ...this.mixer, channels: this.mixer.channels.map(c => c.id === channel ? { ...c, ...patch } : c) }
  }

  /** Старые снимки не сбивают локальную громкость во время жеста и до подтверждения. */
  private merge(server: MixerMsg): MixerMsg {
    return {
      ...server,
      channels: server.channels.map(c => ({ ...c,
        creator: this.volumeSync.resolve(`${c.id}:creator`, c.creator),
        audience: this.volumeSync.resolve(`${c.id}:audience`, c.audience),
      })),
      apps: server.apps.map(a => {
        const volume = this.volumeSync.resolve(`app:${processKey(a.process)}`, a.volume)
        return { ...a, volume, custom: volume !== a.volume ? true : a.custom }
      }),
      devices: server.devices?.map(d => ({ ...d,
        volume: this.volumeSync.resolve(`device:${d.id}`, Math.round(d.volume * 100)) / 100,
      })),
    }
  }

  setPage(pageId: string) { this.send({ type: 'set_page', pageId }) }
  setProfile(profileId: string) { this.send({ type: 'set_profile', profileId }) }

  createProfile(name?: string, copyFromProfileId?: string) {
    this.send({ type: 'create_profile', name, copyFromProfileId })
  }

  renameProfile(profileId: string, name: string) {
    this.send({ type: 'rename_profile', profileId, name })
  }

  duplicateProfile(profileId: string, name?: string) {
    this.send({ type: 'duplicate_profile', profileId, name })
  }

  deleteProfile(profileId: string) {
    this.send({ type: 'delete_profile', profileId })
  }

  createPage(profileId?: string, name?: string) {
    this.send({ type: 'create_page', profileId, name })
  }

  renamePage(pageId: string, name: string, profileId?: string) {
    this.send({ type: 'rename_page', pageId, name, profileId })
  }

  deletePage(pageId: string, profileId?: string) {
    this.send({ type: 'delete_page', pageId, profileId })
  }

  movePage(pageId: string, delta: number, profileId?: string) {
    this.send({ type: 'move_page', pageId, delta, profileId })
  }

  setBrightness(monitorId: string, value: number) {
    const v = Math.round(Math.min(100, Math.max(0, value)))
    this.monitors = this.monitors.map(m => m.id === monitorId ? { ...m, brightness: v } : m)

    const key = `b:${monitorId}`
    const slot = this.monitorTimers.get(key)
    if (slot) { slot.pending = v; return }

    this.send({ type: 'set_brightness', monitorId, value: v })
    const entry = { pending: null as number | null, timer: 0 }
    const tick = () => {
      if (entry.pending === null) { this.monitorTimers.delete(key); return }
      const next = entry.pending
      entry.pending = null
      this.send({ type: 'set_brightness', monitorId, value: next })
      entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    }
    entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    this.monitorTimers.set(key, entry)
  }

  setContrast(monitorId: string, value: number) {
    const v = Math.round(Math.min(100, Math.max(0, value)))
    this.monitors = this.monitors.map(m => m.id === monitorId ? { ...m, contrast: v } : m)

    const key = `c:${monitorId}`
    const slot = this.monitorTimers.get(key)
    if (slot) { slot.pending = v; return }

    this.send({ type: 'set_contrast', monitorId, value: v })
    const entry = { pending: null as number | null, timer: 0 }
    const tick = () => {
      if (entry.pending === null) { this.monitorTimers.delete(key); return }
      const next = entry.pending
      entry.pending = null
      this.send({ type: 'set_contrast', monitorId, value: next })
      entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    }
    entry.timer = window.setTimeout(tick, VOLUME_SEND_MS)
    this.monitorTimers.set(key, entry)
  }

  setAllBrightness(value: number) {
    const v = Math.round(Math.min(100, Math.max(0, value)))
    for (const m of this.monitors) {
      if (m.supportedCapabilities.includes('brightness')) {
        this.setBrightness(m.id, v)
      }
    }
  }

  updateCheck() { this.send({ type: 'update_check' }) }

  scheduleSet(task: Record<string, unknown>) { this.lastError = ''; this.send({ type: 'schedule_set', task } as never) }
  scheduleDelete(id: string) { this.send({ type: 'schedule_delete', id } as never) }

  updateInstall() { this.send({ type: 'update_install' }) }

  setMicConfig(config: MicConfig) {
    if (this.mic) this.mic = { ...this.mic, config }
    this.send({ type: 'mic_config', config })
  }

  micPreset(name: string) { this.send({ type: 'mic_preset', name }) }

  micEnable(enabled: boolean) { this.send({ type: 'mic_enable', enabled }) }

  toolsScript(op: 'add' | 'remove' | 'start' | 'stop' | 'toggle' | 'restart' | 'autostart', args: { id?: string; path?: string; name?: string; value?: boolean } = {}) {
    this.send({ type: 'tools_script', op, ...args })
  }

  toolsClicker(args: { op?: 'start' | 'stop' | 'toggle'; intervalMs?: number; button?: string }) {
    this.send({ type: 'tools_clicker', ...args })
  }

  toolsHotkeys(items: HotkeyDraft[]) {
    this.send({ type: 'tools_hotkeys', items })
  }

  /** Устройство вывода звука для приложения; null возвращает устройство по умолчанию */
  setAppOutput(process: string, deviceId: string | null) {
    if (this.mixer) this.mixer = { ...this.mixer, apps: this.mixer.apps.map(a => a.process === process ? { ...a, output: deviceId } : a) }
    this.send({ type: 'set_app_output', process, deviceId })
  }

  /** Монитор для приложения: его окна переносятся туда; null убирает привязку */
  setAppMonitor(process: string, monitorId: string | null) {
    const key = process.trim().toLowerCase().replace(/\.exe$/, '')
    const next = { ...this.appMonitors }
    if (monitorId) next[key] = monitorId
    else delete next[key]
    this.appMonitors = next
    this.send({ type: 'set_app_monitor', process, monitorId })
  }

  /** Запирать мышь на мониторе приложения, пока оно активно */
  setAppMouseLock(process: string, enabled: boolean) {
    const key = process.trim().toLowerCase().replace(/\.exe$/, '')
    this.appMouseLock = enabled ? [...this.appMouseLock.filter(k => k !== key), key] : this.appMouseLock.filter(k => k !== key)
    this.send({ type: 'set_app_mouse_lock', process, enabled })
  }

  /** Курсор в центр монитора */
  monitorCursor(monitorId: string) { this.send({ type: 'monitor_cursor', monitorId }) }

  /** Запереть мышь внутри монитора; null снимает замок. Замок только на одном мониторе. */
  monitorLock(monitorId: string | null) {
    this.monitors = this.monitors.map(m => ({ ...m, cursorLocked: monitorId !== null && m.id === monitorId }))
    this.send({ type: 'monitor_lock', monitorId })
  }

  /** Затемнение 0..100: 100 это чёрный экран, 0 убирает слой */
  monitorDim(monitorId: string, value: number) {
    const v = Math.round(Math.min(100, Math.max(0, value)))
    this.monitors = this.monitors.map(m => m.id === monitorId ? { ...m, dim: v } : m)
    this.send({ type: 'monitor_dim', monitorId, value: v })
  }

  monitorPrimary(monitorId: string) { this.send({ type: 'monitor_primary', monitorId }) }

  /** Снять затемнение со всех мониторов и замок мыши */
  monitorRelease() {
    this.monitors = this.monitors.map(m => ({ ...m, dim: 0, cursorLocked: false }))
    this.send({ type: 'monitor_release' })
  }

  setMonitorInput(monitorId: string, inputCode: number) {
    this.monitors = this.monitors.map(m => m.id === monitorId ? { ...m, activeInput: inputCode } : m)
    this.send({ type: 'set_monitor_input', monitorId, inputCode })
  }

  setDisplayTopology(topology: string) {
    this.currentTopology = topology
    this.send({ type: 'set_display_topology', topology })
  }

  saveDisplayProfile(name: string) {
    this.send({ type: 'save_display_profile', name })
  }

  applyDisplayProfile(profileId: string) {
    this.activeDisplayProfileId = profileId
    this.send({ type: 'apply_display_profile', profileId })
  }

  identifyMonitors() { this.send({ type: 'monitor_identify' } as never) }
  matchBrightness() { this.send({ type: 'monitor_match_brightness' } as never) }
  saveImagePreset(name: string) { this.send({ type: 'monitor_preset_save', name } as never) }
  applyImagePreset(id: string) { this.send({ type: 'monitor_preset_apply', id } as never) }
  deleteImagePreset(id: string) { this.send({ type: 'monitor_preset_delete', id } as never) }
  setLinkBrightness(enabled: boolean) { this.linkBrightness = enabled; this.send({ type: 'monitor_link', enabled } as never) }

  deleteDisplayProfile(profileId: string) {
    this.send({ type: 'delete_display_profile', profileId })
  }

  runAction(slotIndex: number) {
    this.send({ type: 'run_action', slotIndex })
  }

  runActionDirect(actionType: string, params: Record<string, string> = {}) {
    this.send({ type: 'run_action', actionType, params })
  }

  setActionSlot(pageId: string, index: number, actionType: string | null, name: string, icon: string, params: Record<string, string> = {}) {
    this.send({ type: 'set_action_slot', pageId, index, actionType, name, icon, params })
    if (this.snapshot) {
      for (const p of this.snapshot.profiles) {
        for (const pg of p.pages) {
          if (pg.id === pageId) {
            const slot = pg.actions.find(a => a.index === index)
            if (slot) {
              slot.actionType = actionType
              slot.name = name
              slot.icon = icon
              slot.params = params
            }
          }
        }
      }
    }
  }

  setTrackSlot(pageId: string, index: number, channel: string | null, name: string, icon: string, color: string) {
    this.send({ type: 'set_track_slot', pageId, index, channel, name, icon, color })
    if (this.snapshot) {
      for (const p of this.snapshot.profiles) {
        for (const pg of p.pages) {
          if (pg.id === pageId) {
            const slot = pg.tracks.find(t => t.index === index)
            if (slot) {
              slot.channel = channel
              slot.name = name
              slot.icon = icon
              slot.color = color
            }
          }
        }
      }
    }
  }

  connectObs(url?: string, password?: string) {
    this.send({ type: 'obs_connect', url, password })
  }

  getActionSlotState(index: number): ActionSlotState | undefined {
    return this.actionsState?.slots?.[index]
  }

  setDefaultDevice(deviceId: string) {
    if (this.mixer?.devices) {
      this.mixer = {
        ...this.mixer,
        devices: this.mixer.devices.map(d => ({ ...d, isDefault: d.id === deviceId })),
      }
    }
    this.send({ type: 'set_default_device', deviceId })
  }

  setAudienceDevice(deviceId: string | null) {
    if (this.mixer) {
      this.mixer = { ...this.mixer, audienceDeviceId: deviceId }
    }
    this.send({ type: 'set_audience_device', deviceId })
  }

  setDeviceVolume(deviceId: string, value: number, muted?: boolean) {
    const device = this.devices.find(d => d.id === deviceId)
    if (device?.volumeAvailable === false) return
    let v = Math.round(Math.min(100, Math.max(0, value)))
    if (device?.volumeSource === 'sinilink') v = Math.round(Math.round(v * 30 / 100) * 100 / 30)
    const target = `device:${deviceId}`
    if (muted === undefined) this.volumeSync.set(target, target, v)
    else this.volumeSync.forget(target)
    if (this.mixer?.devices) {
      this.mixer = {
        ...this.mixer,
        devices: this.mixer.devices.map(d =>
          d.id === deviceId
            ? { ...d, volume: v / 100, muted: muted !== undefined ? muted : d.muted }
            : d
        ),
      }
    }
    if (muted === undefined) this.queueVolume(target, target, { type: 'set_device_volume', deviceId, value: v })
    else {
      this.flushVolume(target)
      this.send({ type: 'set_device_volume', deviceId, value: v, muted })
    }
  }

  forgetPairing() {
    try { localStorage.removeItem(tokenKey(this.host)) } catch { /* ignore */ }
  }

  requestSettings() { this.send({ type: 'settings_get' }) }
  saveSettings(section: 'general' | 'weather' | 'screensaver' | 'internet' | 'appearance' | 'alerts', value: unknown) { this.lastError=''; this.send({ type: 'settings_set', section, value }) }
  checkInternet(){this.send({type:'internet_check'})}
  screensaverAction(op: 'preview' | 'windows_settings') { this.send({ type: 'screensaver_action', op }) }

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
      case 'tools': {
        // Список скриптов виден в каталоге действий: при изменении имён запрашиваем каталог заново
        const names = (m: ToolsMsg | null) => (m?.scripts ?? []).map(s => s.name).join('|')
        const changed = this.tools !== null && names(this.tools) !== names(msg)
        this.tools = msg
        if (changed) this.send({ type: 'get_snapshot' })
        break
      }
      case 'mic':
        this.mic = msg
        this.micMeters = msg.meters
        break
      case 'weather':
        this.weather = msg
        break
      case 'internet':
        this.internet = msg.state
        break
      case 'settings':
        this.settings = msg
        this.agentName = msg.agentName
        if (msg.appearance) design.applyRemote(msg.appearance)     // общий вид часов и темы с других устройств
        break
      case 'mic_meters':
        this.micMeters = { inputDb: msg.inputDb, outputDb: msg.outputDb, reductionDb: msg.reductionDb, gateOpen: msg.gateOpen }
        break
      case 'schedule':
        this.schedule = msg
        break
      case 'assistant':
        this.assistant = msg
        this.assistantAt = Date.now()
        break
      case 'update':
        this.update = msg
        break
      case 'pair_info':
        this.pairInfo = msg
        break
      case 'mixer':
        this.mixer = this.merge(msg)
        break
      case 'vu': {
        // мгновенная атака и плавное падение, как у настоящего индикатора
        const next: Record<string, number> = {}
        for (const [id, level] of Object.entries(msg.levels)) {
          next[id] = Math.max(level, (this.vu[id] ?? 0) - VU_DECAY)
        }
        this.vu = next
        break
      }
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
      case 'monitors':
        this.monitors = msg.monitors
        this.displayProfiles = msg.profiles
        this.imagePresets = msg.imagePresets ?? []
        this.linkBrightness = !!msg.linkBrightness
        this.activeDisplayProfileId = msg.activeProfileId ?? null
        this.currentTopology = msg.currentTopology ?? null
        this.monitorsNotice = msg.notice ?? null
        this.appMonitors = msg.appMonitors ?? {}
        this.appMouseLock = msg.appMouseLock ?? []
        break
      case 'action_descriptors':
        this.actionDescriptors = msg.descriptors
        break
      case 'actions_state':
        this.actionsState = msg
        break
      case 'action_result':
        if (!msg.success && msg.error) this.lastError = msg.error
        break
      case 'error':
        if (msg.code.startsWith('pin_')) {
          this.pairError = msg.message
          this.pinLocked = msg.code === 'pin_locked'
        }
        else this.lastError = msg.message
        break
    }
  }

  /** После переподключения подписки на сервере нет, восстанавливаем её. */
  private resubscribe() {
    this.send({type:'internet_get'})
    if (this.metricsWatchers > 0) this.send({ type: 'subscribe', streams: ['metrics'] })
    if (this.vuWatchers > 0) this.send({ type: 'subscribe', streams: ['vu'] })
  }

  /** Отправляет фразу голосовому помощнику (как это делает Ирина) и возвращает ответ агента. */
  async voiceCommand(phrase: string): Promise<{ ok: boolean; reply: string }> {
    const token = this.token()
    if (!token) return { ok: false, reply: 'Нет токена: подключитесь к агенту по PIN.' }
    try {
      const r = await fetch(`${location.protocol}//${this.host}/api/voice`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token}` },
        body: JSON.stringify({ phrase }),
      })
      const j = await r.json() as { ok?: boolean; reply?: string; message?: string; error?: string }
      return { ok: r.ok && !!j.ok, reply: j.reply ?? j.message ?? j.error ?? `Ошибка ${r.status}` }
    } catch {
      return { ok: false, reply: 'Агент недоступен.' }
    }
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
design.syncHook = value => client.saveSettings('appearance', value)
