<script lang="ts">
  import { onMount } from 'svelte'
  import { design } from '../design.svelte'
  import { steamId, defaultNumerals, hms, WORLD_CLOCKS } from '../steampunk'
  import SkeletonWatch from './SkeletonWatch.svelte'
  import NixieClock from './NixieClock.svelte'
  import InfoWidgets from './InfoWidgets.svelte'

  let now = $state(new Date())
  const ALARM_KEY = 'dp.clock.alarm'
  let alarm = $state({ on: false, min: 7 * 60 })
  try { const s = JSON.parse(localStorage.getItem(ALARM_KEY) ?? 'null'); if (s) alarm = { on: !!s.on, min: Number(s.min) || 0 } } catch { /* значения по умолчанию */ }
  let timerLeft = $state(0)
  let timerTotal = $state(0)
  let running = $state(false)
  let ringing = $state(false)

  const id = $derived(steamId(design.value.scheme))
  const numerals = $derived(design.value.numerals || defaultNumerals(id))
  const p2 = (n: number) => String(n).padStart(2, '0')

  onMount(() => {
    const i = setInterval(() => {
      now = new Date()
      if (running && timerLeft > 0 && --timerLeft === 0) { running = false; ringing = true }
      if (alarm.on && now.getHours() * 60 + now.getMinutes() === alarm.min && now.getSeconds() === 0) { ringing = true; alarm.on = false; saveAlarm() }
    }, 1000)
    return () => clearInterval(i)
  })

  let beepTimer: ReturnType<typeof setInterval> | undefined
  function beep() {
    try {
      const ctx = new AudioContext(), osc = ctx.createOscillator(), gain = ctx.createGain()
      osc.frequency.value = 880; gain.gain.value = 0.15
      osc.connect(gain); gain.connect(ctx.destination)
      osc.start(); osc.stop(ctx.currentTime + 0.25)
      osc.onended = () => ctx.close()
    } catch { /* звук недоступен: остаётся визуальный сигнал */ }
  }
  $effect(() => {
    if (!ringing) return
    beep(); beepTimer = setInterval(beep, 1000)
    return () => clearInterval(beepTimer)
  })

  const saveAlarm = () => { try { localStorage.setItem(ALARM_KEY, JSON.stringify(alarm)) } catch { /* без сохранения */ } }
  const shiftAlarm = (d: number) => { alarm.min = (alarm.min + d + 1440) % 1440; saveAlarm() }
  const toggleAlarm = () => { alarm.on = !alarm.on; saveAlarm() }
  const until = $derived.by(() => {
    const cur = now.getHours() * 60 + now.getMinutes(), d = (alarm.min - cur + 1440) % 1440
    return `через ${Math.floor(d / 60)} ч ${d % 60} мин`
  })
  const start = (m: number) => { timerTotal = timerLeft = m * 60; running = true; ringing = false }
  const mmss = (s: number) => `${p2(Math.floor(s / 60))}:${p2(s % 60)}`
  const dateTxt = $derived(now.toLocaleDateString('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' }))
  const world = $derived(WORLD_CLOCKS.map(([n, tz]) => { const [h, m] = hms(tz, now.getTime()); return { n, tz, t: `${p2(h)}:${p2(m)}` } }))
</script>

<div class="clock-block">
  <section class="card hero">
    <SkeletonWatch theme={design.value.scheme} {numerals} size={220} />
    <NixieClock theme={design.value.scheme} size={34} seconds />
    <div class="date">{dateTxt}</div>
  </section>

  <section class="card">
    <h4>Будильник</h4>
    <div class="big num">{p2(Math.floor(alarm.min / 60))}:{p2(alarm.min % 60)}</div>
    <div class="row">
      <button onclick={() => shiftAlarm(-60)}>−1 ч</button><button onclick={() => shiftAlarm(-5)}>−5</button>
      <button onclick={() => shiftAlarm(5)}>+5</button><button onclick={() => shiftAlarm(60)}>+1 ч</button>
    </div>
    <div class="row"><button class:on={alarm.on} onclick={toggleAlarm}>{alarm.on ? 'Вкл' : 'Выкл'}</button><small>{alarm.on ? until : 'не задан'}</small></div>
  </section>

  <section class="card">
    <h4>Таймер</h4>
    <div class="big num">{mmss(timerLeft)}</div>
    <div class="prog"><i style:width="{timerTotal ? (100 * (timerTotal - timerLeft)) / timerTotal : 0}%"></i></div>
    <div class="row">
      {#each [1, 5, 25] as m}<button onclick={() => start(m)}>{m} мин</button>{/each}
      <button onclick={() => (running = !running)} disabled={!timerLeft}>{running ? 'Пауза' : 'Пуск'}</button>
      <button onclick={() => { running = false; timerLeft = timerTotal = 0 }}>Сброс</button>
    </div>
    {#if ringing}<button class="ring" onclick={() => (ringing = false)}>⏰ Время! Нажмите, чтобы выключить</button>{/if}
  </section>

  <section class="card">
    <h4>Мировое время</h4>
    <div class="worlds">
      {#each world as w}
        <div class="wc"><SkeletonWatch theme={design.value.scheme} {numerals} tz={w.tz} size={96} seconds={false} /><span>{w.n}</span><b class="num">{w.t}</b></div>
      {/each}
    </div>
  </section>

  <InfoWidgets />
</div>

<style>
  .clock-block { display: grid; grid-template-columns: repeat(auto-fit, minmax(230px, 1fr)); gap: 10px; }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 12px 14px; display: flex; flex-direction: column; gap: 8px; min-width: 0; }
  .hero { align-items: center; grid-row: span 2; justify-content: center; }
  .date { color: var(--fg-muted); font-size: 13px; text-transform: capitalize; }
  h4 { margin: 0; font-size: 11px; letter-spacing: .12em; text-transform: uppercase; color: var(--fg-muted); font-weight: 600; }
  small { color: var(--fg-muted); font-size: 12px; }
  .big { font-size: 34px; font-weight: 500; }
  .row { display: flex; gap: 6px; flex-wrap: wrap; align-items: center; }
  button { background: var(--well); color: var(--fg); border: 1px solid var(--line); border-radius: 8px; padding: 6px 10px; font: inherit; font-size: 13px; cursor: pointer; }
  button.on { background: var(--accent); color: var(--on-accent); border-color: var(--accent); }
  button:disabled { opacity: .4; cursor: default; }
  .prog { height: 6px; background: var(--well); border-radius: 3px; overflow: hidden; }
  .prog i { display: block; height: 100%; background: var(--accent); transition: width 1s linear; }
  .ring { background: var(--danger); color: #fff; border-color: var(--danger); }
  .worlds { display: grid; grid-template-columns: repeat(2, 1fr); gap: 8px; }
  .wc { display: flex; flex-direction: column; align-items: center; font-size: 14px; }
</style>
