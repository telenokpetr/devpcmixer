<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from '../client.svelte'

  // Подписка на метрики живёт, пока блок на экране
  onMount(() => client.watchMetrics())

  const v = $derived(client.metrics)

  const num = (x: number | null | undefined, digits = 0) => (x === null || x === undefined ? '—' : x.toFixed(digits))
  const speed = (bytes: number | null | undefined) => {
    if (bytes === null || bytes === undefined) return '—'
    const mb = bytes / 1048576
    return mb >= 1 ? `${mb.toFixed(1)} МБ/с` : `${(bytes / 1024).toFixed(0)} КБ/с`
  }

  const cards = $derived([
    { label: 'CPU', value: `${num(v['cpu.load'])}%`, sub: v['cpu.temp'] != null ? `${num(v['cpu.temp'])}°` : '', hot: (v['cpu.load'] ?? 0) > 90 || (v['cpu.temp'] ?? 0) > 85 },
    { label: 'GPU', value: `${num(v['gpu.load'])}%`, sub: v['gpu.temp'] != null ? `${num(v['gpu.temp'])}°` : '', hot: (v['gpu.load'] ?? 0) > 95 || (v['gpu.temp'] ?? 0) > 85 },
    { label: 'RAM', value: `${num(v['ram.used'], 1)} ГБ`, sub: v['ram.load'] != null ? `${num(v['ram.load'])}%` : '', hot: (v['ram.load'] ?? 0) > 90 },
    { label: 'Сеть ↓', value: speed(v['net.down']), sub: `↑ ${speed(v['net.up'])}`, hot: false },
  ])
</script>

<div class="metrics-block">
  {#each cards as c}
    <div class="m" class:hot={c.hot}>
      <span class="lbl">{c.label}</span>
      <span class="val num">{c.value}</span>
      {#if c.sub}<span class="sub num">{c.sub}</span>{/if}
    </div>
  {/each}
</div>

<style>
  .metrics-block { display: grid; grid-template-columns: repeat(auto-fit, minmax(130px, 1fr)); gap: 10px; }
  .m { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 12px 14px; display: flex; flex-direction: column; gap: 2px; }
  .m.hot { border-color: var(--danger); }
  .lbl { font-size: 11px; text-transform: uppercase; letter-spacing: .1em; color: var(--fg-muted); }
  .val { font-size: 24px; font-weight: 500; }
  .sub { font-size: 13px; color: var(--fg-muted); }
</style>
