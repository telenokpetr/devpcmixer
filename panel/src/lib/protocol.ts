// Типы сообщений протокола. Источник правды: protocol/PROTOCOL.md

export interface AgentInfo { name: string; version: string; port: number }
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
export interface AppState { process: string; name: string; channel: string; volume: number; muted: boolean; active: boolean }
export interface MixerMsg {
  type: 'mixer'; activeMix: MixName; link: boolean; muteAll: boolean
  device?: string; channels: ChannelState[]; apps: AppState[]
}
/** levels: уровень сигнала по каналам, целое 0..100 по шкале от -60 до 0 дБ */
export interface VuMsg { type: 'vu'; t: number; levels: Record<string, number> }

export type ServerMsg =
  | WelcomeMsg | PairedMsg | PongMsg | SnapshotMsg | StateMsg | ErrorMsg | MetricsInfoMsg | MetricsMsg | MixerMsg | VuMsg

export type ClientMsg =
  | { type: 'hello'; clientName: string; token?: string }
  | { type: 'pair'; pin: string; clientName: string }
  | { type: 'ping' }
  | { type: 'get_snapshot' }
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
