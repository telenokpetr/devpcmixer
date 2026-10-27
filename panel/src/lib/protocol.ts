// Типы сообщений протокола. Источник правды: protocol/PROTOCOL.md

export interface AgentInfo { name: string; version: string; port: number }
export interface WeatherMsg {
  type: 'weather'; city: string; temperature: number; code: number; condition: string; windSpeed: number
  feelsLike?: number | null; humidity?: number | null; precipitation?: number | null
  updatedAt?: string | null
  source?: string; sourceUrl?: string; forecastAt?: string | null; pressureMmHg?: number | null
}
export interface ChannelInfo { id: string; name: string; kind: 'playback' | 'input' }

export interface TrackSlot { index: number; channel?: string | null; name: string; icon: string; color: string }
export interface ActionSlot { index: number; actionType?: string | null; name: string; icon: string; params: Record<string, string> }
export interface Page { id: string; name: string; tracks: TrackSlot[]; actions: ActionSlot[] }
export interface Profile { id: string; name: string; activePageId: string; pages: Page[] }

export interface WelcomeMsg { type: 'welcome'; agent: AgentInfo; paired: boolean; deviceId?: string }
export interface PairedMsg { type: 'paired'; token: string; deviceId: string }
export interface PongMsg { type: 'pong'; t: number }
export interface SnapshotMsg {
  type: 'snapshot'; agent: AgentInfo; profiles: Profile[]; channels: ChannelInfo[]
  activeProfileId: string; activePageId: string
}
export interface StateMsg { type: 'state'; activeProfileId: string; activePageId: string }
export interface ErrorMsg { type: 'error'; code: string; message: string; replyTo?: string }

export interface DriveInfo { letter: string; label: string; totalGb: number }
export interface HardwareInfo { cpuName?: string; cpuCores: number; gpuName?: string; ramTotalGb: number; drives: DriveInfo[] }
export interface MetricDef { id: string; label: string; unit: string; group: string; max?: number }
export interface MetricsInfoMsg { type: 'metrics_info'; hardware: HardwareInfo; catalog: MetricDef[]; warnings: string[] }
/** v: значение метрики по id; null или отсутствие ключа означает, что датчик недоступен. */
export interface MetricsMsg { type: 'metrics'; t: number; v: Record<string, number | null>; cores: number[] }

export type MixName = 'creator' | 'audience'

export interface ChannelState {
  id: string; creator: number; audience: number
  creatorMuted: boolean; audienceMuted: boolean
  /** false: у канала нет источника (нет микрофона, нет линейного входа) */
  available: boolean
  /** true: канал управляет громкостью приложений; пока false, приложения сохраняют свою громкость */
  engaged: boolean
}
export interface AudioDeviceDef {
  id: string
  name: string
  isDefault: boolean
  isDefaultCommunications: boolean
  flow: string
  volume: number
  muted: boolean
  volumeAvailable?: boolean
  volumeSource?: 'windows' | 'sinilink'
}

/** custom: у приложения своя громкость или mute, фейдер канала их не меняет */
export interface AppState { process: string; name: string; channel: string; volume: number; muted: boolean; active: boolean; custom?: boolean; output?: string | null; deviceId?: string | null }
/** Состояние выхода Audience: enabled — устройство выбрано, active — выход реально играет, message — пояснение для пользователя */
export interface AudienceStatus { enabled: boolean; active: boolean; message: string; sources: number }
export interface MixerMsg {
  type: 'mixer'; activeMix: MixName; link: boolean; muteAll: boolean
  device?: string; channels: ChannelState[]; apps: AppState[]
  devices?: AudioDeviceDef[]
  audienceDeviceId?: string | null
  audience?: AudienceStatus
  /** Windows позволяет назначать приложениям устройство вывода */
  canRouteApps?: boolean
}
/** levels: уровень сигнала по каналам, целое 0..100 по шкале от -60 до 0 дБ */
export interface VuMsg { type: 'vu'; t: number; levels: Record<string, number> }

export interface MonitorInputDef { code: number; name: string }
export interface DisplayMonitor {
  id: string
  name: string
  isInternal: boolean
  brightness: number | null
  contrast: number | null
  supportedCapabilities: string[]
  inputs: MonitorInputDef[]
  activeInput: number | null
  isOnline: boolean
  /** Положение и размер на общем рабочем столе, основной ли монитор, затемнение 0..100 и замок мыши */
  x?: number
  y?: number
  width?: number
  height?: number
  isPrimary?: boolean
  dim?: number
  cursorLocked?: boolean
}

export interface DisplayProfile {
  id: string
  name: string
  topology?: string | null
  encodedConfig?: string | null
}

/** Итог последней долгой команды: смена режима экранов или применение профиля. */
export interface MonitorsNotice {
  ok: boolean
  message: string
  /** unix ms */
  at: number
}

export interface MonitorsMsg {
  type: 'monitors'
  monitors: DisplayMonitor[]
  profiles: DisplayProfile[]
  activeProfileId?: string | null
  currentTopology?: string | null
  notice?: MonitorsNotice | null
  /** Приложение (имя процесса) → идентификатор монитора, на который переносятся его окна */
  appMonitors?: Record<string, string>
  /** Приложения, для которых мышь запирается на их мониторе, пока они активны */
  appMouseLock?: string[]
  imagePresets?: { id: string; name: string }[]
  linkBrightness?: boolean
}

export interface ActionParamDef {
  name: string
  label: string
  type: string
  options?: string[] | null
  defaultValue?: string | null
}

export interface ActionDescriptor {
  type: string
  name: string
  category: string
  defaultIcon: string
  parameters: ActionParamDef[]
}

export interface ActionSlotState {
  active: boolean
  title?: string | null
  subtitle?: string | null
  icon?: string | null
}

export interface MediaState {
  isPlaying: boolean
  title?: string | null
  artist?: string | null
  album?: string | null
}

export interface ObsState {
  connected: boolean
  streaming: boolean
  recording: boolean
  currentScene?: string | null
  scenes: string[]
}

export interface DiscordState {
  connected: boolean
  muted: boolean
  deafened: boolean
  username?: string | null
}

export interface ActionDescriptorsMsg {
  type: 'action_descriptors'
  descriptors: ActionDescriptor[]
}

export interface ActionsStateMsg {
  type: 'actions_state'
  media?: MediaState | null
  obs?: ObsState | null
  discord?: DiscordState | null
  slots: Record<number, ActionSlotState>
}

export interface ActionResultMsg {
  type: 'action_result'
  success: boolean
  error?: string | null
  replyTo?: string | null
}

export interface ScheduleItem { id: string; title: string; kind: string; time: string; date?: string | null; repeat: string; days: number; command?: string | null; enabled: boolean }
export interface UpcomingItem { id: string; title: string; kind: string; at: number }
export interface ScheduleMsg { type: 'schedule'; tasks: ScheduleItem[]; upcoming: UpcomingItem[]; serverNow: number }
export interface AssistantEntry { at: number; kind: 'heard' | 'said' | 'command' | 'error' | 'status'; text: string }
export interface AssistantMsg { type: 'assistant'; ageSeconds: number; everSeen: boolean; info: Record<string, string>; entries: AssistantEntry[] }
export interface UpdateMsg { type: 'update'; current: string; latest: string | null; available: boolean; status: string; notes: string | null; busy: boolean }
export interface PairInfoMsg { type: 'pair_info'; pin: string; expiresAt: number; addresses: string[] }

export interface ScriptState { id: string; name: string; path: string; kind: string; running: boolean; pid: number | null; autoStart: boolean; missing: boolean; args: string }
export interface DetectedScript { name: string; path: string; pid: number }
export interface HotkeyState { id: string; keys: string; actionType: string; params: Record<string, string>; registered: boolean; error?: string | null }
export interface HotkeyDraft { id: string; keys: string; actionType: string; params: Record<string, string> }
export interface ToolsMsg {
  type: 'tools'
  scripts: ScriptState[]
  detected: DetectedScript[]
  autoClicker: { running: boolean; intervalMs: number; button: string; clicks: number }
  hotkeys: HotkeyState[]
  scriptEngineAvailable: boolean
  notice?: string | null
}

export interface MicConfig {
  enabled: boolean
  outputDeviceId: string | null
  inputDeviceId: string | null
  inputGainDb: number
  outputGainDb: number
  highPass: boolean
  highPassHz: number
  denoise: { enabled: boolean; strength: number }
  gate: { enabled: boolean; thresholdDb: number; attackMs: number; holdMs: number; releaseMs: number; rangeDb: number }
  eq: { enabled: boolean; lowDb: number; midDb: number; midHz: number; midQ: number; highDb: number }
  compressor: { enabled: boolean; thresholdDb: number; ratio: number; attackMs: number; releaseMs: number; kneeDb: number; makeupDb: number }
  limiter: { enabled: boolean; ceilingDb: number }
  toAudience: boolean
  audienceLevel: number
  preset: string
}
export interface MicMeters { inputDb: number; outputDb: number; reductionDb: number; gateOpen: boolean }
export interface MicMsg {
  type: 'mic'
  config: MicConfig
  status: { enabled: boolean; running: boolean; message: string }
  meters: MicMeters
  inputs?: { id: string; name: string; isDefault: boolean }[]
}

export interface AgentSettingsMsg {
  type: 'settings'; agentName: string; autoStart: boolean; windowsSaverAvailable: boolean
  weather: { enabled: boolean; city: string; latitude: number; longitude: number; refreshMinutes: number; provider: string; rp5Url: string }
  screensaver: { allMonitors: boolean; showWeather: boolean; showSystem: boolean; showAudio: boolean }
  internet?: { automatic: boolean; providerHost: string }
  alerts?: { overheat: boolean; memory: boolean; disk: boolean; update: boolean }
  appearance?: { scheme: string; saverStyle: 'classic' | 'steampunk' | 'theme'; numerals: 'roman' | 'arabic' | ''; animatedBg: boolean } | null
}
export interface InternetState {
  automatic: boolean; providerHost: string; busy: boolean
  report?: { checkedAt: string; providerHost: string; googlePingMs?: number | null; googleLossPercent: number; providerPingMs?: number | null; providerLossPercent: number; downloadMbps?: number | null; downloadBytes: number; googleError?: string; providerError?: string; downloadError?: string } | null
}
export type ServerMsg =
  | {type:'internet';state:InternetState}
  | AgentSettingsMsg
  | WeatherMsg
  | WelcomeMsg
  | PairedMsg
  | PongMsg
  | SnapshotMsg
  | StateMsg
  | ErrorMsg
  | MetricsInfoMsg
  | MetricsMsg
  | MixerMsg
  | VuMsg
  | MonitorsMsg
  | ActionDescriptorsMsg
  | ActionsStateMsg
  | ActionResultMsg
  | PairInfoMsg
  | UpdateMsg
  | AssistantMsg
  | ScheduleMsg
  | ToolsMsg
  | MicMsg
  | ({ type: 'mic_meters' } & MicMeters)

export type ClientMsg =
  | { type: 'settings_get' }
  | { type: 'settings_set'; section: 'general' | 'weather' | 'screensaver' | 'internet'; value: unknown }
  | { type: 'internet_get' | 'internet_check' }
  | { type: 'screensaver_action'; op: 'preview' | 'windows_settings' }
  | { type: 'hello'; clientName: string; token?: string }
  | { type: 'pair'; pin: string; clientName: string }
  | { type: 'ping' }
  | { type: 'get_snapshot' }
  | { type: 'get_pair_info' }
  | { type: 'update_check' }
  | { type: 'update_install' }
  | { type: 'get_monitors' }
  | { type: 'get_action_descriptors' }
  | { type: 'set_page'; pageId: string }
  | { type: 'set_profile'; profileId: string }
  | { type: 'subscribe'; streams: string[] }
  | { type: 'unsubscribe'; streams: string[] }
  | { type: 'set_volume'; channel: string; mix: MixName; value: number }
  | { type: 'set_mute'; channel: string; mix: MixName; muted: boolean }
  | { type: 'set_mix'; mix: MixName }
  | { type: 'set_link'; link: boolean }
  | { type: 'set_mute_all'; muted: boolean }
  | { type: 'assign_app'; process: string; channel: string }
  | { type: 'set_brightness'; monitorId: string; value: number }
  | { type: 'monitor_cursor'; monitorId: string }
  | { type: 'monitor_lock'; monitorId: string | null }
  | { type: 'monitor_dim'; monitorId: string; value: number }
  | { type: 'monitor_primary'; monitorId: string }
  | { type: 'monitor_release' }
  | { type: 'mic_config'; config: MicConfig }
  | { type: 'mic_preset'; name: string }
  | { type: 'mic_enable'; enabled: boolean }
  | { type: 'tools_script'; op: 'add' | 'remove' | 'start' | 'stop' | 'toggle' | 'restart' | 'autostart'; id?: string; path?: string; name?: string; value?: boolean }
  | { type: 'tools_clicker'; op?: 'start' | 'stop' | 'toggle'; intervalMs?: number; button?: string }
  | { type: 'tools_hotkeys'; items: HotkeyDraft[] }
  | { type: 'set_app_output'; process: string; deviceId: string | null }
  | { type: 'set_app_monitor'; process: string; monitorId: string | null }
  | { type: 'set_app_mouse_lock'; process: string; enabled: boolean }
  | { type: 'set_contrast'; monitorId: string; value: number }
  | { type: 'set_monitor_input'; monitorId: string; inputCode: number }
  | { type: 'set_display_topology'; topology: string }
  | { type: 'save_display_profile'; name: string }
  | { type: 'apply_display_profile'; profileId: string }
  | { type: 'delete_display_profile'; profileId: string }
  | { type: 'run_action'; slotIndex?: number; actionType?: string; params?: Record<string, string> }
  | { type: 'set_action_slot'; pageId: string; index: number; actionType?: string | null; name: string; icon: string; params: Record<string, string> }
  | { type: 'set_track_slot'; pageId: string; index: number; channel?: string | null; name: string; icon: string; color: string }
  | { type: 'obs_connect'; url?: string; password?: string }
  | { type: 'set_default_device'; deviceId: string }
  | { type: 'set_audience_device'; deviceId: string | null }
  | { type: 'set_app'; process: string; volume?: number; muted?: boolean; reset?: boolean }
  | { type: 'set_device_volume'; deviceId: string; value?: number; volume?: number; muted?: boolean }
  | { type: 'create_profile'; name?: string; copyFromProfileId?: string }
  | { type: 'rename_profile'; profileId: string; name: string }
  | { type: 'duplicate_profile'; profileId: string; name?: string }
  | { type: 'delete_profile'; profileId: string }
  | { type: 'create_page'; profileId?: string; name?: string }
  | { type: 'rename_page'; pageId: string; name: string; profileId?: string }
  | { type: 'delete_page'; pageId: string; profileId?: string }
  | { type: 'move_page'; pageId: string; delta: number; profileId?: string }

