<script lang="ts">
  import { onMount } from 'svelte'
  import { ui } from '../ui.svelte'

  let { level = null, source = 'Основной выход' }: { level?: number | null; source?: string } = $props()
  const value = $derived(level === null ? 0 : Math.max(0, Math.min(100, level)))
  const db = $derived(value * .6 - 60)
  type Meter = { setLevel: (value: number | null) => void; resize: () => void; destroy: () => void }
  let canvas: HTMLCanvasElement
  let meter = $state.raw<Meter>()

  onMount(() => {
    const api = (window as unknown as { DeckPanelMeter: { create: (canvas: HTMLCanvasElement) => Meter } }).DeckPanelMeter
    meter = api.create(canvas)
    return () => meter?.destroy()
  })
  $effect(() => { if (!ui.saverActive) meter?.setLevel(level) })
</script>

<section class="instrument" aria-label="Основной уровень звука">
  <div class="instrument-head"><span>ОСНОВНОЙ ВЫХОД</span><span class="signal" class:peak={value >= 95}>{level === null ? 'НЕТ ДАННЫХ' : value >= 95 ? 'PEAK' : 'LIVE'}</span></div>
  <div role="meter" aria-label="Пиковый уровень основного выхода" aria-valuemin="-60" aria-valuemax="0" aria-valuenow={level === null ? undefined : db} aria-valuetext={level === null ? 'Нет данных' : `${db.toFixed(1)} dBFS`}>
    <canvas bind:this={canvas} width="400" height="400" aria-hidden="true"></canvas>
  </div>
  <div class="instrument-foot"><span title={source}>{source}</span><b>{level === null ? '—' : value === 0 ? '≤ −60 dBFS' : `${db.toFixed(1)} dBFS`}</b></div>
</section>

<style>
  .instrument { width: 100%; max-width: 460px; background: #1d211f; padding: 12px; border: 1px solid #4b5147; border-radius: 12px; box-shadow: inset 0 1px 0 #ffffff0d, 0 6px 18px #0003; }
  .instrument-head, .instrument-foot { display: flex; justify-content: space-between; align-items: center; gap: 12px; color: #c4c2ab; font-size: 10px; letter-spacing: .08em; }
  .instrument-head { padding: 0 4px 4px; }
  .signal { color: #9cb895; font-size: 9px; letter-spacing: .03em; }
  .signal.peak { color: #f87b65; }
  canvas { display: block; width: 100%; height: auto; }
  .instrument-foot { padding: 4px 4px 0; letter-spacing: 0; }
  .instrument-foot span { overflow: hidden; white-space: nowrap; text-overflow: ellipsis; }
  .instrument-foot b { white-space: nowrap; font-variant-numeric: tabular-nums; }
</style>
