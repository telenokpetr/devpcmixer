/**
 * Оформление панели: тема, акцентный цвет, размер интерфейса и какие блоки показывать на главном экране.
 * Настройки хранятся в браузере устройства (у телефона и планшета они могут быть разными).
 * Базовая тема «NRA» по макету: почти чёрный фон, фиолетовый акцент #7C47F6, светлый акцент #A78BFA, скругление 14 px.
 */

export type Scheme =
  | 'studio' | 'nra' | 'sliders' | 'forest' | 'pixel' | 'amber' | 'light' | 'amoled'
  | 'brass' | 'night' | 'mono' | 'halloween' | 'gs-rainbow' | 'gs-violet' | 'gs-red' | 'gs-green' | 'blueprint'

export const SCHEMES: { id: Scheme; name: string; bg: string; panel: string; accent: string }[] = [
  { id: 'studio', name: 'Студия', bg: '#15171b', panel: '#22252a', accent: '#f0525c' },
  { id: 'nra', name: 'Stream Console', bg: '#18171c', panel: '#222127', accent: '#a543f5' },
  { id: 'sliders', name: 'Фейдеры', bg: '#16191a', panel: '#202425', accent: '#f4bf45' },
  { id: 'forest', name: 'Тёмно-зелёная', bg: '#050A07', panel: '#0B130E', accent: '#2FD27A' },
  { id: 'pixel', name: 'Pixel', bg: '#131314', panel: '#1E1F20', accent: '#A8C7FA' },
  { id: 'amber', name: 'Янтарная', bg: '#0f1115', panel: '#171a21', accent: '#ffc83d' },
  { id: 'amoled', name: 'AMOLED', bg: '#000000', panel: '#0A0A0C', accent: '#7C47F6' },
  { id: 'light', name: 'Светлая', bg: '#F4F5F8', panel: '#FFFFFF', accent: '#6D3AE6' },
  { id: 'brass', name: 'Латунь и медь', bg: '#14100c', panel: '#1c1610', accent: '#b08040' },
  { id: 'night', name: 'Ночь', bg: '#0f1216', panel: '#151a20', accent: '#6a869f' },
  { id: 'mono', name: 'Графит', bg: '#121212', panel: '#1a1a1a', accent: '#bdbdbd' },
  { id: 'halloween', name: 'Хэллоуин', bg: '#0d1517', panel: '#131d20', accent: '#f08a24' },
  { id: 'gs-rainbow', name: 'G-Shock Радуга', bg: '#0e0f11', panel: '#16181b', accent: '#ffb81a' },
  { id: 'gs-violet', name: 'G-Shock Фиолет', bg: '#0e0f11', panel: '#16181b', accent: '#a66bf0' },
  { id: 'gs-red', name: 'G-Shock Красный', bg: '#0e0f11', panel: '#16181b', accent: '#e03a3a' },
  { id: 'gs-green', name: 'G-Shock Сталь', bg: '#3f6e55', panel: '#335a46', accent: '#aeb4b9' },
  { id: 'blueprint', name: 'Чертёж', bg: '#f2f2f3', panel: '#f8f9fa', accent: '#5980a6' },
]

export const ACCENTS = ['#7C47F6', '#3b82f6', '#22c55e', '#ec4899', '#ffc83d', '#f97316', '#06b6d4']

export type BlockId = 'quickmix' | 'tracks' | 'side' | 'actions' | 'metrics' | 'clock'

/** Блок главного экрана: порядок, ширина в колонках сетки из 12 и минимальная высота в px (0 = по содержимому). */
export interface BlockLayout { order: number; w: number; h: number }
export type Layout = Record<BlockId, BlockLayout>

export const BLOCK_IDS: BlockId[] = ['quickmix', 'tracks', 'side', 'actions', 'metrics', 'clock']
export const BLOCK_NAMES: Record<BlockId, string> = { quickmix: 'Быстрый микс', tracks: 'Ползунки', side: 'Режимы', actions: 'Кнопки', metrics: 'Показатели ПК', clock: 'Часы и виджеты' }
export const MIN_COLS = 2
export const MIN_BLOCK_H = 60

export const DEFAULT_LAYOUT: Layout = {
  quickmix: { order: 0, w: 12, h: 0 },
  tracks: { order: 1, w: 10, h: 0 },
  side: { order: 2, w: 2, h: 0 },
  actions: { order: 3, w: 10, h: 0 },
  metrics: { order: 4, w: 12, h: 0 },
  clock: { order: 5, w: 12, h: 0 },
}

/** Приводит сохранённую раскладку к допустимому виду: неизвестные блоки отбрасываются, числа ограничиваются. */
function normalizeLayout(raw: unknown): Layout {
  const src = (raw && typeof raw === 'object' ? raw : {}) as Record<string, Partial<BlockLayout>>
  const items = BLOCK_IDS.map(id => {
    const d = DEFAULT_LAYOUT[id], r = src[id] ?? {}
    const num = (v: unknown, fallback: number) => (typeof v === 'number' && Number.isFinite(v) ? v : fallback)
    return {
      id,
      order: num(r.order, d.order),
      w: Math.min(12, Math.max(MIN_COLS, Math.round(num(r.w, d.w)))),
      h: Math.max(0, Math.round(num(r.h, d.h))),
    }
  }).sort((a, b) => a.order - b.order)
  const out = {} as Layout
  items.forEach((it, i) => { out[it.id] = { order: i, w: it.w, h: it.h && it.h < MIN_BLOCK_H ? MIN_BLOCK_H : it.h } })
  return out
}

export interface Design {
  scheme: Scheme
  /** Свой акцентный цвет; пустая строка значит цвет темы */
  accent: string
  /** Размер интерфейса: 0.9, 1 или 1.12 */
  zoom: number
  showQuickMix: boolean
  showApps: boolean
  showDevices: boolean
  /** Блок «Показатели ПК» на главном экране (по умолчанию скрыт) */
  showMetrics: boolean
  /** Анимированный фон тем (шестерни, звёзды, частицы); выключайте на слабых устройствах */
  animatedBg: boolean
  /** Блок «Часы и виджеты»: часы-скелетон, Nixie, будильник, таймер, погода, система, факт дня */
  showClock: boolean
  /** Вид заставки: classic — прежняя, steampunk — часы и шестерни */
  saverStyle: 'classic' | 'steampunk' | 'theme'
  saverMode: 'center' | 'gears'
  /** Цифры циферблата; пустая строка — по теме */
  numerals: 'roman' | 'arabic' | ''
  saverDim: boolean
  saverDimAfter: number
  layout: Layout
}

const KEY = 'deckpanel.design'
const KEY_PER_PROFILE = 'deckpanel.design.perProfile'
const profileKey = (id: string) => `deckpanel.design.p.${id}`
const DEFAULT: Design = { scheme: 'studio', accent: '', zoom: 1, showQuickMix: true, showApps: true, showDevices: true, showMetrics: false, animatedBg: true, showClock: false, saverStyle: 'classic', saverMode: 'center', numerals: '', saverDim: true, saverDimAfter: 60, layout: DEFAULT_LAYOUT }

function load(key = KEY): Design {
  try {
    const raw = localStorage.getItem(key)
    if (raw) {
      const saved = JSON.parse(raw)
      return { ...DEFAULT, ...saved, layout: normalizeLayout(saved.layout) }
    }
  } catch { /* приватный режим или повреждённое значение: берём настройки по умолчанию */ }
  return { ...DEFAULT }
}

function read(key: string): string | null {
  try { return localStorage.getItem(key) } catch { return null }
}
function hasKey(key: string): boolean { return read(key) !== null }

function hexToRgb(hex: string): [number, number, number] | null {
  const m = /^#?([0-9a-f]{6})$/i.exec(hex.trim())
  if (!m) return null
  const n = parseInt(m[1], 16)
  return [(n >> 16) & 255, (n >> 8) & 255, n & 255]
}

/** Светлая версия цвета для подсветки: смешивание с белым. */
function lighten([r, g, b]: [number, number, number], t = 0.35): string {
  const mix = (c: number) => Math.round(c + (255 - c) * t)
  return `rgb(${mix(r)}, ${mix(g)}, ${mix(b)})`
}

/** Цвет текста на акценте: тёмный на светлом фоне и белый на тёмном. */
function onAccent([r, g, b]: [number, number, number]): string {
  return (0.299 * r + 0.587 * g + 0.114 * b) > 160 ? '#111' : '#fff'
}

export interface SyncedDesign { scheme: Scheme; saverStyle: Design['saverStyle']; numerals: Design['numerals']; animatedBg: boolean }
const SYNCED_KEYS = ['scheme', 'saverStyle', 'numerals', 'animatedBg']
function pickSynced(d: Design): SyncedDesign { return { scheme: d.scheme, saverStyle: d.saverStyle, numerals: d.numerals, animatedBg: d.animatedBg } }

class DesignState {
  value = $state<Design>(load())
  /** true: у каждого профиля своё оформление и раскладка (на этом устройстве) */
  perProfile = $state(read(KEY_PER_PROFILE) === '1')
  private profileId: string | null = null

  constructor() {
    // One-time application of the approved Studio appearance; retain layouts and all device settings.
    if (read('deckpanel.studio.applied') !== '1') {
      this.value = { ...this.value, scheme: 'studio' }
      this.save()
      try { localStorage.setItem('deckpanel.studio.applied', '1') } catch { /* unavailable storage */ }
    }
    this.apply()
  }

  /** Подписчик на смену общих полей (тема, вид часов, цифры, анимация): клиент отправляет их агенту, чтобы они применились на всех устройствах */
  syncHook: ((value: SyncedDesign) => void) | null = null

  update(patch: Partial<Design>) {
    this.value = { ...this.value, ...patch }
    this.save()
    this.apply()
    if (this.syncHook && SYNCED_KEYS.some(key => key in patch)) this.syncHook(pickSynced(this.value))
  }

  /** Общий вид от агента: применяется без обратной отправки */
  applyRemote(remote: SyncedDesign) {
    const next = pickSynced({ ...this.value, ...remote })
    if (JSON.stringify(next) === JSON.stringify(pickSynced(this.value))) return
    this.value = { ...this.value, ...next }
    this.save()
    this.apply()
  }

  private save() {
    const key = this.perProfile && this.profileId ? profileKey(this.profileId) : KEY
    try { localStorage.setItem(key, JSON.stringify(this.value)) } catch { /* не запомнится, не страшно */ }
  }

  /** Вызывается при смене активного профиля: подгружает его оформление (или общее, если своего ещё нет). */
  useProfile(id: string | null) {
    if (id === this.profileId) return
    this.profileId = id
    if (!this.perProfile || !id) return
    this.value = hasKey(profileKey(id)) ? load(profileKey(id)) : load()
    this.apply()
  }

  /** Включает или выключает своё оформление для каждого профиля. Текущее оформление остаётся за текущим профилем. */
  setPerProfile(on: boolean) {
    this.perProfile = on
    try { localStorage.setItem(KEY_PER_PROFILE, on ? '1' : '0') } catch { /* ignore */ }
    if (on) this.save()
    else this.value = load()
    this.apply()
  }

  /** Блоки главного экрана в порядке показа. */
  get blocks(): BlockId[] {
    return [...BLOCK_IDS].sort((a, b) => this.value.layout[a].order - this.value.layout[b].order)
  }

  /** Меняет размер блока (ширина в колонках, высота в px). */
  resizeBlock(id: BlockId, patch: Partial<Pick<BlockLayout, 'w' | 'h'>>) {
    this.update({ layout: normalizeLayout({ ...this.value.layout, [id]: { ...this.value.layout[id], ...patch } }) })
  }

  /** Переносит блок на место другого блока. */
  moveBlock(id: BlockId, target: BlockId) {
    const ids = this.blocks
    const from = ids.indexOf(id), to = ids.indexOf(target)
    if (from < 0 || to < 0 || from === to) return
    ids.splice(to, 0, ids.splice(from, 1)[0])
    const next = {} as Layout
    ids.forEach((b, i) => { next[b] = { ...this.value.layout[b], order: i } })
    this.update({ layout: next })
  }

  resetLayout() {
    this.update({ layout: normalizeLayout(null) })
  }

  reset() {
    this.update({ ...DEFAULT })
  }

  /** Применяет оформление к странице: тема и размер через атрибуты, акцент через переменные CSS. */
  apply() {
    if (typeof document === 'undefined') return
    const root = document.documentElement
    root.dataset.theme = this.value.scheme
    root.style.setProperty('--ui-zoom', String(this.value.zoom))

    const rgb = hexToRgb(this.value.accent)
    for (const name of ['--accent', '--accent-hi', '--accent-rgb', '--on-accent']) root.style.removeProperty(name)
    if (rgb) {
      root.style.setProperty('--accent', this.value.accent)
      root.style.setProperty('--accent-hi', lighten(rgb))
      root.style.setProperty('--accent-rgb', rgb.join(', '))
      root.style.setProperty('--on-accent', onAccent(rgb))
    }
    const bg = SCHEMES.find(s => s.id === this.value.scheme)?.bg ?? '#07090C'
    document.querySelector('meta[name="theme-color"]')?.setAttribute('content', bg)
  }
}

export const design = new DesignState()
