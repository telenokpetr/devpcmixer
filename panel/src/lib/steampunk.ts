/**
 * Общие расчёты для часов-скелетона, часов G-Shock, Nixie, заставки и виджетов набора «Steampunk clock design».
 * Формулы и палитры перенесены из макетов Watch, Clock, Nixie и Saver без изменений.
 */

export type WatchVariant = 'steampunk' | 'gshock'
export type Numerals = 'roman' | 'arabic'
export const STEAM_THEMES = ['brass', 'night', 'mono', 'halloween', 'gs-rainbow', 'gs-violet', 'gs-red', 'gs-green', 'blueprint'] as const

const f = (n: number) => n.toFixed(1)
const pol = (r: number, a: number): [number, number] => [r * Math.cos(a), r * Math.sin(a)]
export const rnd = (i: number, k: number) => { const x = Math.sin(i * 127.1 + k * 311.7) * 43758.5453; return x - Math.floor(x) }

// ---- палитры ----
type Vars = Record<string, string>
const ramp = (name: string, a: string[]): Vars => Object.fromEntries(a.map((c, i) => [`--color-${name}-${i + 1}00`, c]))
const dk = (bg: string, surface: string, text: string, rgb: string, acc: string, acc2: string, ar: string[], nr: string[]): Vars => ({
  '--color-bg': bg, '--color-surface': surface, '--color-text': text, '--color-divider': `rgba(${rgb},0.2)`,
  '--color-accent': acc, '--color-accent-2': acc2, ...ramp('accent', ar), ...ramp('neutral', nr),
})
const rgbOf = (h: string) => [1, 3, 5].map(i => parseInt(h.slice(i, i + 2), 16))
const mx = (a: string, b: string, t: number) => '#' + rgbOf(a).map((v, i) => Math.round(v + (rgbOf(b)[i] - v) * t).toString(16).padStart(2, '0')).join('')

/** Переменные цвета темы (рампа акцента и нейтральных, цвета стрелок и свечения циферблата). */
export function themeVars(id: string): Vars {
  if (id === 'brass') return dk('#14100c', '#1b1511', '#e0d2b8', '224,210,184', '#b08040', '#b8704c',
    ['#2a1d12', '#42301b', '#5e4423', '#7f5c2e', '#a07838', '#bb9355', '#d0ae7a', '#e2caa0', '#f0e2c4'],
    ['#241c15', '#372c21', '#4e3f2f', '#69563f', '#867052', '#a48d6c', '#bfaa8a', '#d7c6a8', '#ebdfc8'])
  if (id === 'night') return { ...dk('#0f1216', '#161a20', '#dde2e7', '221,226,231', '#6a869f', '#7f9bb5',
    ['#1b2631', '#293a4b', '#3b5167', '#506a84', '#6a869f', '#8aa3ba', '#a8bccd', '#c6d3de', '#e2e9ef'],
    ['#25272b', '#363a40', '#4e535b', '#686e77', '#858b94', '#a3a8b0', '#c0c4ca', '#dadde1', '#eeeff1']), '--wgo': '0.3', '--wg': 'drop-shadow(0 0 4px rgba(150,190,230,0.55))' }
  if (id === 'halloween') return { ...dk('#0d1517', '#142024', '#e8e3d0', '232,227,208', '#f08a24', '#f1d54a',
    ['#2e1a0a', '#4b2a10', '#6e3f15', '#94571b', '#bd7122', '#e08a2c', '#f2a850', '#f8c786', '#fde6c4'],
    ['#18252a', '#243940', '#365058', '#4d6c75', '#688a93', '#88a7af', '#a9c2c8', '#c9dadd', '#e6eff0']),
    '--wf': '#1b3338', '--wl': '#e08a2a', '--wh': '#f1ead8', '--whf': '#f1ead8', '--wt': '#ff9a2e', '--wa': '#ff9a2e', '--wg': 'drop-shadow(0 0 5px #ff7a1a)', '--wmo': '1', '--wgo': '0.12' }
  if (id.startsWith('gs-')) {
    const hex = ({ 'gs-rainbow': '#ffb81a', 'gs-violet': '#a66bf0', 'gs-red': '#e03a3a', 'gs-green': '#7fb897' } as Vars)[id]
    const ar = [0.14, 0.28, 0.42, 0.62].map(t => mx('#0e0f11', hex, t)).concat(hex, [0.2, 0.4, 0.6, 0.8].map(t => mx(hex, '#ffffff', t)))
    const rain = id === 'gs-rainbow'
    return {
      ...dk('#0e0f11', '#17181b', '#e6e7e9', '230,231,233', hex, '#8a9099', ar,
        ['#202124', '#323438', '#4a4d52', '#656970', '#83878f', '#a2a6ad', '#c0c3c8', '#dadcdf', '#eeeff0']),
      '--gb': rain ? 'rgba(235,238,240,0.22)' : '#2a2b2e', '--gb2': rain ? 'rgba(255,255,255,0.08)' : '#18191b', '--gbs': rain ? '#c9ced3' : '#5b5d63',
      '--gd': rain ? '#08080a' : '#101113', '--gl': ({ 'gs-violet': '#cdb8ff', 'gs-red': '#ff7a7a' } as Vars)[id] || '#d9dfd8',
      ...(id === 'gs-green' ? { '--gb': '#aeb4b9', '--gb2': '#1a1c1b', '--gbs': '#e1e4e6', '--gd': '#3f6e55', '--gh': '#0c0d0d', '--ghs': '#d3d7da' } : {}),
    }
  }
  if (id === 'mono') return { ...dk('#121212', '#1a1a1a', '#d8d8d8', '216,216,216', '#bdbdbd', '#8a8a8a',
    ['#1c1c1c', '#303030', '#484848', '#666666', '#858585', '#a3a3a3', '#bdbdbd', '#d4d4d4', '#ebebeb'],
    ['#202020', '#333333', '#4b4b4b', '#686868', '#878787', '#a6a6a6', '#c2c2c2', '#dadada', '#efefef']), '--wgo': '0' }
  if (id === 'blueprint') return dk('#f2f2f3', '#f8f9fa', '#1d1f20', '29,31,32', '#5980a6', '#d96a2b',
    ['#e4ebf2', '#cfdceb', '#b4c8de', '#93b0cc', '#7399bb', '#5980a6', '#46698c', '#34506c', '#233749'],
    ['#e9e9ea', '#d6d7d8', '#bcbec0', '#9fa2a5', '#82868a', '#686c70', '#4f5357', '#383b3e', '#222426'])
  return themeVars('brass')
}

/** Цвет свечения ламп Nixie и других подсвеченных элементов. */
export const GLOW: Record<string, string> = { mono: '#e8e8e8', blueprint: '#d96a2b', halloween: '#ff7a1a', 'gs-rainbow': '#ffb81a', 'gs-violet': '#b98cff', 'gs-red': '#ff4d4d', 'gs-green': '#9be0b7' }
export const glowOf = (id: string) => GLOW[id] ?? '#ff9a4a'

/** Тема панели → тема часов; обычные темы панели рисуются в латуни. */
export function steamId(scheme: string): string {
  return (STEAM_THEMES as readonly string[]).includes(scheme) ? scheme : 'brass'
}
export const variantOf = (id: string): WatchVariant => (id.startsWith('gs-') ? 'gshock' : 'steampunk')
export const gshockIndex = (id: string) => ({ 'gs-rainbow': 'rainbow', 'gs-violet': '#a66bf0', 'gs-red': '#e03a3a', 'gs-green': '#cfd3d6' } as Record<string, string>)[id] ?? 'rainbow'
export const defaultNumerals = (id: string): Numerals => (['halloween', 'mono', 'night'].includes(id) ? 'arabic' : 'roman')
/** Тёмный фон заставки для темы. */
export const SAVER_BG: Record<string, string> = { blueprint: '#06090c', night: '#06090c', brass: '#0c0805', halloween: '#060b0c', 'gs-rainbow': '#050506', 'gs-violet': '#050506', 'gs-red': '#050506', 'gs-green': '#050706', mono: '#000' }
export function saverVars(id: string): Vars {
  const m = ({ blueprint: 'night', night: 'night' } as Vars)[id] ?? id
  return { ...themeVars(m), '--color-bg': SAVER_BG[id] ?? '#0c0805' }
}
export const varsToStyle = (v: Vars) => Object.entries(v).map(([k, x]) => `${k}:${x}`).join(';')

// ---- шестерни ----
export interface GearDef { T: number; x?: number; y?: number; p?: number; a?: number; r?: number; ar?: number; outline?: string; rings?: string; spokes?: string; dot?: string }
const circ = (r: number) => `M${f(r)} 0A${f(r)} ${f(r)} 0 1 0 ${f(-r)} 0A${f(r)} ${f(r)} 0 1 0 ${f(r)} 0Z`
const ring = (cx: number, cy: number, r: number) => `M${f(cx + r)} ${f(cy)}A${f(r)} ${f(r)} 0 1 0 ${f(cx - r)} ${f(cy)}A${f(r)} ${f(r)} 0 1 0 ${f(cx + r)} ${f(cy)}Z`

function gearShape(g: GearDef, ro: number, rr: number, ri: number, rh: number, w: number) {
  const P = 2 * Math.PI / g.T
  let o = ''
  for (let k = 0; k < g.T; k++) {
    const c = k * P
    ;[[rr, c - 0.45 * P], [ro, c - 0.2 * P], [ro, c + 0.2 * P], [rr, c + 0.45 * P]].forEach(([q, a], j) => {
      const [x, y] = pol(q, a); o += (k === 0 && j === 0 ? 'M' : 'L') + f(x) + ' ' + f(y)
    })
  }
  const n = g.T >= 36 ? 6 : g.T >= 30 ? 6 : g.T >= 18 ? 5 : 4
  let s = ''
  for (let k = 0; k < n; k++) {
    const ph = k * 2 * Math.PI / n + 0.3, c = Math.cos(ph), sn = Math.sin(ph)
    s += 'M' + [[rh, -w], [ri, -w], [ri, w], [rh, w]].map(([x, y]) => f(x * c - y * sn) + ' ' + f(x * sn + y * c)).join('L') + 'Z'
  }
  g.outline = o + 'Z'; g.rings = circ(ri) + circ(rh); g.spokes = s; g.dot = f(Math.max(3, rh * 0.5))
}

/** Положение шестерён цепочки в зацеплении. */
function mesh(defs: GearDef[], unit: number, shape: (g: GearDef) => void) {
  defs.forEach(g => {
    g.r = g.T * unit
    if (g.p !== undefined) {
      const p = defs[g.p], a = (g.a! * Math.PI) / 180, d = p.r! + g.r
      g.x = p.x! + d * Math.cos(a); g.y = p.y! + d * Math.sin(a); g.ar = a
    }
    shape(g)
  })
  return defs
}

/** Углы шестерён цепочки в момент s секунд; ведущая вращается со скоростью speed градусов в секунду. */
export function gearRotations(defs: GearDef[], base: number, firstDir = 1): number[] {
  const rot: number[] = []
  defs.forEach((g, i) => {
    if (g.p === undefined) rot[i] = base * (i ? -1 : firstDir)
    else {
      const ap = (g.ar! * 180) / Math.PI
      rot[i] = ap + 180 + 180 / g.T - (defs[g.p].T / g.T) * (rot[g.p] - ap)
    }
  })
  return rot
}

export interface Geo { defs: GearDef[]; spiral: string; ticksMinor: string; ticksMajor: string; rivets: { x: string; y: string }[] }
let geoCache: Geo | null = null
/** Механизм часов-скелетона: семь шестерён, спираль баланса, деления и заклёпки. */
export function watchGeo(): Geo {
  if (geoCache) return geoCache
  const defs = mesh([
    { T: 34, x: -75, y: -55 }, { p: 0, a: 20, T: 18 }, { p: 1, a: -30, T: 24 }, { p: 0, a: 130, T: 16 },
    { p: 1, a: 100, T: 20 }, { p: 4, a: 20, T: 14 }, { p: 2, a: 60, T: 16 },
  ], 2, g => {
    const ro = g.r! + 3, rr = g.r! - 4
    gearShape(g, ro, rr, rr - 5, Math.max(6, g.r! * 0.18), g.r! * 0.06 + 1.5)
  })
  let spiral = ''
  for (let k = 0; k <= 90; k++) { const [x, y] = pol(4 + k * 0.38, k * 0.25); spiral += (k ? 'L' : 'M') + f(x) + ' ' + f(y) }
  let ticksMinor = '', ticksMajor = ''
  for (let k = 0; k < 60; k++) {
    const a = (k * 6 - 90) * Math.PI / 180, c = Math.cos(a), s = Math.sin(a)
    if (k % 5) ticksMinor += `M${f(254 * c)} ${f(254 * s)}L${f(246 * c)} ${f(246 * s)}`
    else ticksMajor += `M${f(254 * c)} ${f(254 * s)}L${f(240 * c)} ${f(240 * s)}`
  }
  const rivets = Array.from({ length: 24 }, (_, k) => { const [x, y] = pol(281, k * Math.PI / 12); return { x: f(x), y: f(y) } })
  return (geoCache = { defs, spiral, ticksMinor, ticksMajor, rivets })
}

let fieldCache: GearDef[] | null = null
/** Крупное поле шестерён заставки в режиме «Часы + шестерни» (холст 1600×900). */
export function gearField(): GearDef[] {
  if (fieldCache) return fieldCache
  return (fieldCache = mesh([
    { T: 44, x: 230, y: 170 }, { p: 0, a: 18, T: 28 }, { p: 1, a: -38, T: 36 }, { p: 1, a: 62, T: 22 }, { p: 2, a: 14, T: 30 }, { p: 4, a: 70, T: 40 },
    { T: 52, x: 1390, y: 730 }, { p: 6, a: 205, T: 30 }, { p: 7, a: 262, T: 38 }, { p: 6, a: -80, T: 26 }, { p: 9, a: -20, T: 34 }, { p: 8, a: 170, T: 24 },
  ], 4.2, g => {
    const r = g.r!, ro = r + r * 0.035 + 1.5, rr = r - r * 0.05 - 2
    gearShape(g, ro, rr, rr - r * 0.07 - 4, Math.max(8, r * 0.16), r * 0.05 + 2)
  }))
}

// ---- циферблат ----
export interface WatchObj { d: string; s: string; w: number; o: number; f: string }
export interface WatchText { t: string; tr: string; s: string }
const o = (d: string, s: string, w: number, op: number, fl = 'none'): WatchObj => ({ d, s, w, o: op, f: fl })
const rad = (r1: number, r2: number, n: number, a0 = 0) => {
  let d = ''
  for (let k = 0; k < n; k++) { const a = a0 + k * 2 * Math.PI / n; d += `M${f(r1 * Math.cos(a))} ${f(r1 * Math.sin(a))}L${f(r2 * Math.cos(a))} ${f(r2 * Math.sin(a))}` }
  return d
}
const ticks = (r1: number, r2: number, n: number, step = 0) => {
  let d = ''
  for (let k = 0; k < n; k++) { if (step && k % step === 0) continue; const a = k * 2 * Math.PI / n; d += `M${f(r1 * Math.cos(a))} ${f(r1 * Math.sin(a))}L${f(r2 * Math.cos(a))} ${f(r2 * Math.sin(a))}` }
  return d
}
function text(t: string, x: number, y: number, z: number, c: string, ls = 1, a = 0, weight = 500): WatchText {
  return { t, tr: `translate(${f(x)} ${f(y - z * 0.35)})${a ? ` rotate(${a})` : ''}`, s: `width:260px;height:40px;display:flex;align-items:center;justify-content:center;font-family:var(--font-heading);font-weight:${weight};font-size:${z}px;letter-spacing:${ls}px;color:${c};white-space:nowrap;line-height:1` }
}

export interface Hands { hourD: string; hourD2: string; minuteD: string; minuteD2: string }
const STEAM_HANDS: Hands = { hourD: 'M0 24 L-7 8 L-8 -22 L0 -128 L8 -22 L7 8 Z', hourD2: ring(0, -72, 9), minuteD: 'M0 30 L-5.5 10 L-6 -40 L0 -200 L6 -40 L5.5 10 Z', minuteD2: 'M0 -60 V-150' }

/** Отделка циферблата-скелетона для скина темы и форма стрелок. */
export function steamSkin(skin: string, now = new Date()): { sd: WatchObj[]; st: WatchText[] } & Hands {
  const sd: WatchObj[] = [], st: WatchText[] = []
  const A7 = 'var(--color-accent-700)', A6 = 'var(--color-accent-600)'
  let h = STEAM_HANDS
  if (skin === 'brass') {
    sd.push(o(rad(240, 256, 180), A6, 0.7, 0.55), o(ring(0, 0, 262), A6, 1, 0.6), o(ring(0, 0, 266), A6, 0.6, 0.5), o(ring(0, 0, 232), A6, 0.8, 0.6))
    st.push(text('21 JEWELS', 78, 150, 12, A7, 4), text('AUTOMATIC', 78, 168, 10, A7, 4))
    h = { hourD: 'M0 26 L-4 4 L-4 -58 C-15 -70 -13 -92 0 -112 C13 -92 15 -70 4 -58 L4 4 Z', hourD2: ring(0, -84, 5.5), minuteD: 'M0 30 L-3.5 6 L-3.5 -150 C-10 -160 -9 -178 0 -202 C9 -178 10 -160 3.5 -150 L3.5 6 Z', minuteD2: ring(0, -168, 6) }
  } else if (skin === 'night') {
    for (let i = 0; i < 110; i++) { const r = 24 + rnd(i, 1) * 200, a = rnd(i, 2) * 6.283; sd.push(o(ring(r * Math.cos(a), r * Math.sin(a), 0.8 + rnd(i, 3) * 1.4), 'none', 0, 0.25 + rnd(i, 4) * 0.65, 'var(--color-accent-800)')) }
    const ph = ((((now.getTime() / 86400000) - 10962.1) / 29.530588) % 1 + 1) % 1, dx = (ph < 0.5 ? 1 : -1) * 60 * (1 - Math.cos(ph * 2 * Math.PI)) / 2
    sd.push(o(ring(0, 152, 44), A7, 1.5, 0.9, 'var(--wf, var(--color-bg))'), o(ring(0, 152, 30), 'none', 0, 1, 'var(--color-accent-700)'), o(ring(dx, 152, 30), 'none', 0, 1, 'var(--wf, var(--color-bg))'), o(ring(0, 152, 44), A7, 1.5, 0.9))
    st.push(text('LUNA', 0, 214, 11, A7, 6))
    h = { hourD: 'M0 24 L-8 6 L-6 -100 L0 -124 L6 -100 L8 6 Z', hourD2: 'M0 -18 V-98', minuteD: 'M0 30 L-7 8 L-5 -182 L0 -208 L5 -182 L7 8 Z', minuteD2: 'M0 -18 V-180' }
  } else if (skin === 'mono') {
    sd.push(o('M148 -17 H206 V17 H148 Z', A7, 1.5, 1, 'var(--wf, var(--color-bg))'), o(ring(0, 0, 232), A7, 1, 0.5))
    st.push(text(String(now.getDate()), 178, 7, 24, 'var(--color-accent-900)', 1), text('AUTOMATIC', 0, -140, 12, A7, 7), text('SWISS MADE', 0, 160, 10, A7, 6))
    h = { hourD: 'M-6 24 H6 V-112 H-6 Z', hourD2: '', minuteD: 'M-5 30 H5 V-204 H-5 Z', minuteD2: '' }
  } else if (skin === 'blueprint') {
    sd.push(o(ring(0, 0, 300), A6, 1, 0.8), o(rad(296, 306, 24), A6, 1, 0.9), o('M-306 0H306M0 -306V306', A6, 0.8, 0.5), o('M-240 -296H240M-240 -302V-290M240 -302V-290', A6, 1, 0.9), o(ring(0, 0, 160), A6, 0.8, 0.45))
    st.push(text('Ø 44.0', 0, -280, 14, A7, 3), text('SECTION A–A', -200, 292, 11, A7, 3), text('1:1', 220, 292, 11, A7, 3))
    h = { hourD: 'M0 22 L-3 22 L-2.5 -118 L0 -130 L2.5 -118 L3 22 Z', hourD2: ring(0, 40, 5), minuteD: 'M0 28 L-2.5 28 L-2 -196 L0 -210 L2 -196 L2.5 28 Z', minuteD2: ring(0, 44, 5) }
  }
  return { sd, st, ...h }
}

export interface Seg { d: string; f: string }
function lcdSegs(H: number, M: number, S: number): Seg[] {
  const on = 'var(--gl,#d9dfd8)', off = 'rgba(217,223,216,0.07)'
  const map = ['abcdef', 'bc', 'abdeg', 'abcdg', 'bcfg', 'acdfg', 'acdefg', 'abc', 'abcdefg', 'abcdfg']
  const hz = (x1: number, x2: number, y: number, t: number) => 'M' + [[x1, y], [x1 + t / 2, y - t / 2], [x2 - t / 2, y - t / 2], [x2, y], [x2 - t / 2, y + t / 2], [x1 + t / 2, y + t / 2]].map(p => f(p[0]) + ' ' + f(p[1])).join('L') + 'Z'
  const vt = (x: number, y1: number, y2: number, t: number) => 'M' + [[x, y1], [x + t / 2, y1 + t / 2], [x + t / 2, y2 - t / 2], [x, y2], [x - t / 2, y2 - t / 2], [x - t / 2, y1 + t / 2]].map(p => f(p[0]) + ' ' + f(p[1])).join('L') + 'Z'
  const out: Seg[] = []
  const digit = (n: number, x0: number, y0: number, w: number, h: number, t: number) => {
    const m = map[n], hh = h / 2, g = t * 0.55
    const segs: Record<string, string> = {
      a: hz(x0 + g, x0 + w - g, y0 + t / 2, t), g: hz(x0 + g, x0 + w - g, y0 + hh, t), d: hz(x0 + g, x0 + w - g, y0 + h - t / 2, t),
      f: vt(x0 + t / 2, y0 + g, y0 + hh - g * 0.5, t), b: vt(x0 + w - t / 2, y0 + g, y0 + hh - g * 0.5, t),
      e: vt(x0 + t / 2, y0 + hh + g * 0.5, y0 + h - g, t), c: vt(x0 + w - t / 2, y0 + hh + g * 0.5, y0 + h - g, t),
    }
    for (const k of 'abcdefg') out.push({ d: segs[k], f: m.includes(k) ? on : off })
  }
  const p = (n: number) => String(n).padStart(2, '0'), hs = p(H), ms = p(M), ss = p(S)
  digit(+hs[0], -64, -18, 17, 34, 3.6); digit(+hs[1], -43, -18, 17, 34, 3.6)
  digit(+ms[0], -9, -18, 17, 34, 3.6); digit(+ms[1], 12, -18, 17, 34, 3.6)
  digit(+ss[0], 40, 2, 9, 14, 2); digit(+ss[1], 52, 2, 9, 14, 2)
  const dot = (x: number, y: number) => `M${f(x - 2)} ${f(y - 2)}h4v4h-4Z`
  const blink = S % 2 === 0 ? on : 'rgba(217,223,216,0.25)'
  out.push({ d: dot(-25, -8), f: blink }, { d: dot(-25, 6), f: blink })
  return out
}

function gDeco(skin: string, acc: string) {
  const deco: WatchObj[] = [], deco2: WatchObj[] = [], texts: WatchText[] = []
  const t = (s: string, x: number, y: number, a: number, z: number, c: string, ls: number) => text(s, x, y, z, c, ls, a, 600)
  if (skin === 'gs-rainbow') {
    deco.push(o(ticks(224, 230, 60), '#cfd3d6', 1.5, 0.55))
    const pal = ['#ff4d4d', '#ffb81a', '#2ee65a', '#1ab8e6']
    ;([['ADJUST', -176, -182, -45], ['LIGHT', 176, -182, 45], ['MODE', -176, 182, 45], ['START', 176, 182, -45]] as const).forEach(([s, x, y, a], i) => texts.push(t(s, x, y, a, 24, pal[i], 2)))
    texts.push(t('PROTECTION', 0, 254, 0, 24, '#ffb81a', 5))
    deco2.push(o(ring(-98, 40, 66), '#ffb81a', 2, 0.9))
  } else if (skin === 'gs-violet') {
    ;[100, 140, 180].forEach(r => deco.push(o(ring(0, 0, r), acc, 1, 0.16)))
    deco.push(o(ticks(220, 228, 60, 5), acc, 2, 0.8), o(ring(0, 0, 214), acc, 1.5, 0.5))
    texts.push(t('WR 20BAR', 48, 56, 0, 11, '#9aa0a8', 2))
    let dots = ''
    for (let k = 0; k < 6; k++) { const a = k * Math.PI / 3; dots += ring(-98 + 50 * Math.cos(a), 40 + 50 * Math.sin(a), 2.2) }
    deco2.push(o(dots, acc, 1, 1, acc), o(ring(-98, 40, 66), acc, 2, 0.8))
  } else if (skin === 'gs-red') {
    let big = ''
    for (let k = 0; k < 60; k += 5) { const a = k * Math.PI / 30; big += `M${f(212 * Math.cos(a))} ${f(212 * Math.sin(a))}L${f(232 * Math.cos(a))} ${f(232 * Math.sin(a))}` }
    deco.push(o(ring(0, 0, 206), acc, 2, 0.9), o(ticks(214, 232, 60, 5), '#e9eaec', 1.5, 0.8), o(big, acc, 3.5, 1))
    texts.push(t('TOUGH SOLAR', 0, -94, 0, 11, '#9aa0a8', 3))
    deco2.push(o(ring(-98, 40, 66), acc, 2.5, 0.95), o(ring(-98, 40, 30), '#3a3d42', 1.5, 1))
  } else if (skin === 'gs-green') {
    let sun = ''
    for (let k = 0; k < 150; k++) { const a = k * 2 * Math.PI / 150; sun += `M${f(24 * Math.cos(a))} ${f(24 * Math.sin(a))}L${f(226 * Math.cos(a))} ${f(226 * Math.sin(a))}` }
    deco.push(o(sun, '#ffffff', 0.7, 0.09), o(ring(0, 0, 228), '#14231a', 6, 0.55), o(ticks(220, 226, 60), '#d9e2dc', 1.2, 0.6))
    texts.push(t('CASIO', 0, -96, 0, 14, '#dfe5e1', 3), t('WR 20BAR', 50, 56, 0, 11, '#dfe5e1', 2))
    deco2.push(o(ring(-98, 40, 66), '#c9ced1', 2, 1), o(ring(-98, 40, 52), '#14231a', 1, 0.7), o(ring(-98, 40, 40), '#14231a', 1, 0.7), o(ring(-98, 40, 28), '#14231a', 1, 0.7))
  }
  return { deco, deco2, texts }
}

const RAINBOW12 = ['#ff4d4d', '#ff7a1a', '#ffb81a', '#e6e61a', '#8ce61a', '#2ee65a', '#1ae6b8', '#1ab8e6', '#1a6ee6', '#6a4de6', '#a64de6', '#e64da6']
let gStatic: { octO: string; octI: string; bolts: string[]; subTicks: string; dots: Record<string, { x: string; y: string; r: string; c: string }[]> } | null = null

export interface GShock {
  octO: string; octI: string; idx: { x1: string; y1: string; x2: string; y2: string; c: string; w: number }[]; bolts: string[]
  dots: { x: string; y: string; r: string; c: string }[]; subTicks: string; subT: string; acc: string
  deco: WatchObj[]; deco2: WatchObj[]; texts: WatchText[]; segs: Seg[]; dateTxt: string
}
/** Циферблат G-Shock: восьмиугольный корпус, цветные индексы, ЖК-окно и малый циферблат секунд. */
export function gshock(index: string, skin: string, H: number, M: number, S: number, now = new Date()): GShock {
  const rain = index === 'rainbow'
  const oct = (R: number) => { let d = ''; for (let k = 0; k < 8; k++) { const a = (22.5 + 45 * k) * Math.PI / 180; d += (k ? 'L' : 'M') + f(R * Math.cos(a)) + ' ' + f(R * Math.sin(a)) } return d + 'Z' }
  if (!gStatic) {
    let subTicks = ''
    for (let k = 0; k < 12; k++) { const a = k * Math.PI / 6, c = Math.cos(a), s = Math.sin(a), r1 = k % 3 ? 52 : 46; subTicks += `M${f(r1 * c)} ${f(r1 * s)}L${f(58 * c)} ${f(58 * s)}` }
    const bolts = Array.from({ length: 8 }, (_, k) => { const a = (22.5 + 45 * k) * Math.PI / 180; return `translate(${f(268 * Math.cos(a))} ${f(268 * Math.sin(a))})` })
    const dots: { x: string; y: string; r: string; c: string }[] = []
    for (let i = 0; i < 70; i++) { const r = 20 + rnd(i, 1) * 150, a = rnd(i, 2) * 6.283; dots.push({ x: f(r * Math.cos(a)), y: f(r * Math.sin(a)), r: f(1.2 + rnd(i, 3) * 3.4), c: RAINBOW12[Math.floor(rnd(i, 4) * 12)] }) }
    gStatic = { octO: oct(300), octI: oct(262), bolts, subTicks, dots: { rainbow: dots } }
  }
  const idx = Array.from({ length: 12 }, (_, k) => {
    const a = (k * 30 - 90) * Math.PI / 180, c = Math.cos(a), s = Math.sin(a), big = k % 3 === 0, r1 = big ? 168 : 180
    return { x1: f(r1 * c), y1: f(r1 * s), x2: f(214 * c), y2: f(214 * s), c: rain ? RAINBOW12[k] : index, w: big ? 24 : 18 }
  })
  const acc = rain ? '#ffb81a' : index
  return {
    octO: gStatic.octO, octI: gStatic.octI, idx, bolts: gStatic.bolts, dots: rain ? gStatic.dots.rainbow : [], subTicks: gStatic.subTicks,
    subT: `rotate(${f(S * 6)})`, acc, ...gDeco(skin, index === 'rainbow' ? '#ffb81a' : index), segs: lcdSegs(H, M, Math.floor(S)),
    dateTxt: now.toLocaleDateString('en-US', { weekday: 'short' }).toUpperCase() + ' ' + now.getDate(),
  }
}

export const romanLabels = ['XII', 'I', 'II', 'III', 'IIII', 'V', 'VI', 'VII', 'VIII', 'IX', 'X', 'XI']
export const arabicLabels = ['12', '1', '2', '3', '4', '5', '6', '7', '8', '9', '10', '11']
export function numeralPositions(numerals: Numerals, skin: string) {
  const labels = numerals === 'arabic' ? arabicLabels : romanLabels
  const all = labels.map((label, k) => { const [x, y] = pol(217, (k * 30 - 90) * Math.PI / 180); return { label, x: f(x), y: f(y), fx: f(x - 40), fy: f(y - 20) } })
  return skin === 'mono' ? all.filter((_, k) => k % 3 === 0) : all
}

/** Часы, минуты и секунды (с долями) в часовом поясе; пустая строка = местное время. */
export function hms(tz: string, t: number): [number, number, number] {
  const d = new Date(t), ms = d.getMilliseconds()
  if (tz) {
    try {
      const p: Record<string, number> = {}
      new Intl.DateTimeFormat('en-GB', { timeZone: tz, hour: 'numeric', minute: 'numeric', second: 'numeric', hourCycle: 'h23' }).formatToParts(d).forEach(x => { p[x.type] = +x.value })
      return [p.hour, p.minute, p.second + ms / 1000]
    } catch { /* неизвестный пояс: местное время */ }
  }
  return [d.getHours(), d.getMinutes(), d.getSeconds() + ms / 1000]
}

// ---- Nixie ----
export interface NixieCell { ch: string; colon: boolean }
export const nixieCells = (text: string): NixieCell[] => text.split('').map(ch => ({ ch, colon: ch === ':' }))

// ---- погода, система, факт дня ----
const CLOUD = 'M17.5 19H9a7 7 0 1 1 6.7-9h1.8a4 4 0 1 1 0 8Z'
/** Значок и описание по коду погоды WMO. */
export function weatherIcon(code: number): { icon: string; desc: string } {
  if (code >= 1 && code <= 3) return { icon: CLOUD, desc: code === 1 ? 'Малооблачно' : code === 2 ? 'Переменная облачность' : 'Пасмурно' }
  if (code === 45 || code === 48) return { icon: CLOUD + 'M5 22h14', desc: 'Туман' }
  if ((code >= 51 && code <= 67) || (code >= 80 && code <= 82)) return { icon: 'M17.5 16H9a7 7 0 1 1 6.7-9h1.8a4 4 0 1 1 0 8ZM8 19v2M12 19v2M16 19v2', desc: code >= 61 || code >= 80 ? 'Дождь' : 'Морось' }
  if ((code >= 71 && code <= 77) || code === 85 || code === 86) return { icon: 'M17.5 16H9a7 7 0 1 1 6.7-9h1.8a4 4 0 1 1 0 8ZM8 20h.01M12 21h.01M16 20h.01', desc: 'Снег' }
  if (code >= 95) return { icon: 'M17.5 16H9a7 7 0 1 1 6.7-9h1.8a4 4 0 1 1 0 8ZM13 16l-3 3h4l-3 3', desc: 'Гроза' }
  return { icon: 'M16 12a4 4 0 1 0-8 0a4 4 0 1 0 8 0ZM12 3v2M12 19v2M3 12h2M19 12h2M5.6 5.6l1.4 1.4M17 17l1.4 1.4M5.6 18.4L7 17M17 7l1.4-1.4', desc: 'Ясно' }
}
export const signed = (n: number | null | undefined) => (n == null ? '—' : (n > 0 ? '+' : n < 0 ? '−' : '') + Math.abs(Math.round(n)) + '°')

export interface SysRow { name: string; val: string; pct: number; hot: boolean }
export interface SysView { bars: number; label: string; net: string; rows: SysRow[] }
/** Сводка «Система»: уровень связи по пингу и строки CPU, GPU, RAM по данным агента. */
export function sysView(v: Record<string, number | null>, internet: { googlePingMs?: number | null; downloadMbps?: number | null } | null | undefined): SysView {
  const ping = internet?.googlePingMs ?? null, mbps = internet?.downloadMbps ?? null
  const bars = ping === null ? 0 : ping < 25 ? 4 : ping < 60 ? 3 : ping < 120 ? 2 : 1
  const row = (name: string, load: number | null | undefined, temp: number | null | undefined, hotTemp = 78): SysRow => {
    const pct = Math.max(0, Math.min(100, Math.round(load ?? 0)))
    return { name, val: load == null ? '—' : `${pct}%${temp != null ? ` · ${Math.round(temp)}°` : ''}`, pct, hot: (temp ?? 0) > hotTemp }
  }
  return {
    bars, label: ['Нет данных', 'Слабое', 'Среднее', 'Хорошее', 'Отличное'][bars],
    net: ping === null ? '—' : `${Math.round(ping)} мс${mbps != null ? ` · ${Math.round(mbps)} Мбит/с` : ''}`,
    rows: [row('CPU', v['cpu.load'], v['cpu.temp']), row('GPU', v['gpu.load'], v['gpu.temp']), { ...row('RAM', v['ram.load'], null), hot: (v['ram.load'] ?? 0) > 90 }],
  }
}

const FALLBACK: Record<string, [number, string][]> = {
  '10-21': [
    [1520, 'Магеллан вошёл в пролив на юге Южной Америки, позже названный его именем.'],
    [1805, 'У мыса Трафальгар британский флот Нельсона разгромил франко-испанский флот.'],
    [1879, 'Томас Эдисон провёл успешное испытание лампы накаливания с угольной нитью, которая горела около 13 часов.'],
    [1945, 'Женщины Франции впервые приняли участие в национальных выборах.'],
    [1959, 'В Нью-Йорке открылся музей Соломона Гуггенхайма по проекту Фрэнка Ллойда Райта.'],
    [1983, 'Метр определили через скорость света: расстояние, которое свет проходит за 1/299 792 458 секунды.'],
  ],
}
export interface Fact { year: string | number; text: string }
const pad2 = (n: number) => String(n).padStart(2, '0')
export const factKey = (d: Date) => `${pad2(d.getMonth() + 1)}-${pad2(d.getDate())}`
/** Факт дня: меняется каждый час; события берутся из Википедии, при отсутствии сети — из встроенного списка. */
export function factOf(events: Fact[] | null, d: Date): { label: string; year: string | number; text: string } {
  const label = pad2(d.getHours()) + ':00'
  const list = events ?? (FALLBACK[factKey(d)] ?? []).map(([year, text]) => ({ year, text }))
  if (!list.length) return { label, year: '', text: 'Факты дня загружаются при подключении к сети.' }
  const e = list[(d.getHours() + d.getDate() * 7) % list.length]
  let t = e.text
  if (t.length > 150) { t = t.slice(0, 150); t = t.slice(0, t.lastIndexOf(' ')).replace(/[,;:\s]+$/, '') + '…' }
  return { label, year: e.year, text: t }
}
export async function loadFacts(d: Date, signal?: AbortSignal): Promise<Fact[] | null> {
  try {
    const r = await fetch('https://api.wikimedia.org/feed/v1/wikipedia/ru/onthisday/events/' + factKey(d).replace('-', '/'), { signal })
    const j = await r.json() as { events?: { year: number; text?: string }[] }
    const ev = (j.events ?? []).filter(e => e.text && e.text.length > 30 && e.text.length < 300).map(e => ({ year: e.year, text: e.text! }))
    return ev.length ? ev : null
  } catch { return null }
}

export const WORLD_CLOCKS: [string, string][] = [['Москва', 'Europe/Moscow'], ['Лондон', 'Europe/London'], ['Нью-Йорк', 'America/New_York'], ['Токио', 'Asia/Tokyo']]
