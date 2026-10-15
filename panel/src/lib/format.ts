/** Форматирование значений метрик. null и undefined означают «датчик недоступен» и дают прочерк. */

export const DASH = '—'

export function fmtNum(v: number | null | undefined, digits = 0): string {
  if (v === null || v === undefined || Number.isNaN(v)) return DASH
  return v.toLocaleString('ru-RU', { minimumFractionDigits: digits, maximumFractionDigits: digits })
}

export function fmtPercent(v: number | null | undefined): string {
  return v === null || v === undefined ? DASH : `${fmtNum(v, 0)}%`
}

export function fmtTemp(v: number | null | undefined): string {
  return v === null || v === undefined ? DASH : `${fmtNum(v, 0)}°`
}

export function fmtPower(v: number | null | undefined): string {
  return v === null || v === undefined ? DASH : `${fmtNum(v, v >= 100 ? 0 : 1)} Вт`
}

export function fmtClock(v: number | null | undefined): string {
  if (v === null || v === undefined) return DASH
  return v >= 1000 ? `${fmtNum(v / 1000, 2)} ГГц` : `${fmtNum(v, 0)} МГц`
}

export function fmtGb(v: number | null | undefined, digits = 1): string {
  return v === null || v === undefined ? DASH : `${fmtNum(v, digits)} ГБ`
}

const RATE_UNITS = ['Б/с', 'КБ/с', 'МБ/с', 'ГБ/с']

/** Скорость в байтах в секунду в удобных единицах: 1 536 000 → «1,5 МБ/с». */
export function fmtRate(bytesPerSec: number | null | undefined): string {
  if (bytesPerSec === null || bytesPerSec === undefined || Number.isNaN(bytesPerSec)) return DASH
  let v = Math.max(0, bytesPerSec)
  let i = 0
  while (v >= 1000 && i < RATE_UNITS.length - 1) { v /= 1000; i++ }
  const digits = i === 0 || v >= 100 ? 0 : v >= 10 ? 1 : 2
  return `${fmtNum(v, digits)} ${RATE_UNITS[i]}`
}

/** Цвет шкалы по заполнению: спокойный, предупреждение, критичный. */
export function levelColor(pct: number | null | undefined, warn = 70, crit = 90): string {
  if (pct === null || pct === undefined) return 'var(--fg-muted)'
  if (pct >= crit) return 'var(--danger)'
  if (pct >= warn) return 'var(--accent)'
  return 'var(--ok)'
}

/** Ключ приложения как в агенте: имя процесса в нижнем регистре без .exe. */
export function processKey(process: string): string {
  return process.trim().toLowerCase().replace(/\.exe$/, '')
}
