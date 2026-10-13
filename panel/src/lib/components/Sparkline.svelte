<script lang="ts">
  import { HISTORY_LENGTH } from '../client.svelte'

  let { values, max, color = 'var(--accent)' }: { values: number[]; max?: number; color?: string } = $props()

  const W = 120
  const H = 36

  // Шкала: фиксированная, если задан max (проценты), иначе по максимуму окна, чтобы пики не упирались в потолок.
  const top = $derived(max ?? Math.max(1, ...values) * 1.15)

  const points = $derived.by(() => {
    if (values.length === 0) return []
    // Ряд растёт справа налево: свежая точка всегда у правого края, пока история не заполнится.
    const step = W / (HISTORY_LENGTH - 1)
    const offset = W - (values.length - 1) * step
    return values.map((v, i) => [offset + i * step, H - Math.min(1, Math.max(0, v / top)) * (H - 2) - 1] as const)
  })

  const line = $derived(points.map(([x, y]) => `${x.toFixed(1)},${y.toFixed(1)}`).join(' '))
  const area = $derived(points.length > 1 ? `${points[0][0].toFixed(1)},${H} ${line} ${points[points.length - 1][0].toFixed(1)},${H}` : '')
</script>

<svg viewBox="0 0 {W} {H}" preserveAspectRatio="none" aria-hidden="true">
  {#if area}<polygon points={area} fill={color} opacity="0.16" />{/if}
  {#if points.length > 1}
    <polyline points={line} fill="none" stroke={color} stroke-width="1.5" vector-effect="non-scaling-stroke" stroke-linejoin="round" />
  {/if}
</svg>

<style>
  svg { display: block; width: 100%; height: 36px; }
</style>
