/**
 * Оформление панели: тема, акцентный цвет, размер интерфейса и какие блоки показывать на главном экране.
 * Настройки хранятся в браузере устройства (у телефона и планшета они могут быть разными).
 * Базовая тема «NRA» по макету: почти чёрный фон, фиолетовый акцент #7C47F6, светлый акцент #A78BFA, скругление 14 px.
 */

export type Scheme = 'nra' | 'forest' | 'pixel' | 'amber' | 'light' | 'amoled'

export const SCHEMES: { id: Scheme; name: string; bg: string; panel: string; accent: string }[] = [
  { id: 'nra', name: 'NRA', bg: '#07090C', panel: '#0D1117', accent: '#7C47F6' },
  { id: 'forest', name: 'Тёмно-зелёная', bg: '#050A07', panel: '#0B130E', accent: '#2FD27A' },
  { id: 'pixel', name: 'Pixel', bg: '#131314', panel: '#1E1F20', accent: '#A8C7FA' },
  { id: 'amber', name: 'Янтарная', bg: '#0f1115', panel: '#171a21', accent: '#ffc83d' },
  { id: 'amoled', name: 'AMOLED', bg: '#000000', panel: '#0A0A0C', accent: '#7C47F6' },
  { id: 'light', name: 'Светлая', bg: '#F4F5F8', panel: '#FFFFFF', accent: '#6D3AE6' },
]

export const ACCENTS = ['#7C47F6', '#3b82f6', '#22c55e', '#ec4899', '#ffc83d', '#f97316', '#06b6d4']

export type BlockId = 'quickmix' | 'tracks' | 'side' | 'actions'

/** Блок главного экрана: порядок, ширина в колонках сетки из 12 и минимальная высота в px (0 = по содержимому). */
export interface BlockLayout { order: number; w: number; h: number }
export type Layout = Record<BlockId, BlockLayout>

export const BLOCK_IDS: BlockId[] = ['quickmix', 'tracks', 'side', 'actions']
export const BLOCK_NAMES: Record<BlockId, string> = { quickmix: 'Быстрый микс', tracks: 'Ползунки', side: 'Режимы', actions: 'Кнопки' }
export const MIN_COLS = 2
export const MIN_BLOCK_H = 60

export const DEFAULT_LAYOUT: Layout = {
  quickmix: { order: 0, w: 12, h: 0 },
  tracks: { order: 1, w: 10, h: 0 },
  side: { order: 2, w: 2, h: 0 },
  actions: { order: 3, w: 10, h: 0 },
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
  layout: Layout
}

const KEY = 'deckpanel.design'
const DEFAULT: Design = { scheme: 'nra', accent: '', zoom: 1, showQuickMix: true, showApps: true, showDevices: true, layout: DEFAULT_LAYOUT }

function load(): Design {
  try {
    const raw = localStorage.getItem(KEY)
    if (raw) {
      const saved = JSON.parse(raw)
      return { ...DEFAULT, ...saved, layout: normalizeLayout(saved.layout) }
    }
  } catch { /* приватный режим или повреждённое значение: берём настройки по умолчанию */ }
  return { ...DEFAULT }
}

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

class DesignState {
  value = $state<Design>(load())

  constructor() {
    this.apply()
  }

  update(patch: Partial<Design>) {
    this.value = { ...this.value, ...patch }
    try { localStorage.setItem(KEY, JSON.stringify(this.value)) } catch { /* не запомнится, не страшно */ }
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
