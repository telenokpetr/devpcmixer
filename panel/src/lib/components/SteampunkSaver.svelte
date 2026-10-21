<script lang="ts">
  import { onMount } from 'svelte'
  import { design } from '../design.svelte'
  import { ui } from '../ui.svelte'
  import { saverPreferences } from '../saverPreferences.svelte'
  import { steamId, defaultNumerals, saverVars, varsToStyle, gearField, gearRotations, rnd } from '../steampunk'
  import SkeletonWatch from './SkeletonWatch.svelte'
  import InfoWidgets from './InfoWidgets.svelte'

  let now = $state(new Date())
  let t0 = Date.now()
  let ang = $state(0)
  let idleSec = $state(0)
  let drift = $state({ x: 0, y: 0 })
  let armed = false

  const id = $derived(steamId(design.value.scheme))
  const style = $derived(varsToStyle(saverVars(id)))
  const numerals = $derived(design.value.numerals || defaultNumerals(id))
  const mode = $derived(design.value.saverMode)
  const field = gearField()
  const rots = $derived(gearRotations(field, ang))
  const p2 = (n: number) => String(n).padStart(2, '0')
  const dim = $derived(design.value.saverDim && idleSec >= design.value.saverDimAfter)
  const locked = $derived(saverPreferences.value.locked)

  onMount(() => {
    let raf = 0, last = 0
    const frame = (ts: number) => { ang = ((ts - t0) / 1000) * 6; last = ts; raf = requestAnimationFrame(frame) }
    raf = requestAnimationFrame(frame)
    const tick = setInterval(() => {
      now = new Date(); idleSec++
      if (mode === 'center' && idleSec % 20 === 0) drift = { x: (rnd(idleSec, 1) - 0.5) * 12, y: (rnd(idleSec, 2) - 0.5) * 10 }
    }, 1000)
    const arm = setTimeout(() => (armed = true), 600)
    return () => { cancelAnimationFrame(raf); clearInterval(tick); clearTimeout(arm); void last }
  })

  function wake() {
    if (!armed) return
    idleSec = 0
    if (!locked) ui.saverActive = false
  }
</script>

<svelte:window onpointerdown={wake} onkeydown={wake} />

<div class="saver" class:dim style="{style};background:var(--color-bg)" role="presentation">
  {#if mode === 'gears'}
    <svg class="field" viewBox="0 0 1600 900" preserveAspectRatio="xMidYMid slice" aria-hidden="true">
      {#each field as g, i}
        <g transform="translate({g.x} {g.y}) rotate({rots[i]})" fill="var(--color-accent-700)" opacity=".28">
          <path d={g.outline} /><path d={g.rings} fill="var(--color-bg)" fill-rule="evenodd" /><path d={g.spokes} />
        </g>
      {/each}
    </svg>
  {/if}
  <div class="stage" style:transform="translate({drift.x}px,{drift.y}px)">
    <SkeletonWatch theme={design.value.scheme} {numerals} size={Math.min(window.innerHeight * 0.62, window.innerWidth * 0.8)} />
    <div class="digital num">{p2(now.getHours())}:{p2(now.getMinutes())}</div>
    <div class="date">{now.toLocaleDateString('ru-RU', { weekday: 'long', day: 'numeric', month: 'long' })}</div>
  </div>
  <div class="side tl"><InfoWidgets show={['weather']} /></div>
  <div class="side bl"><InfoWidgets show={['system']} /></div>
  <div class="side r"><InfoWidgets show={['fact']} /></div>
  {#if locked}
    <button class="unlock" onclick={() => { if (confirm('Выйти из заставки?')) ui.saverActive = false }}>🔒</button>
  {/if}
</div>

<style>
  .saver { position: fixed; inset: 0; z-index: 10000; overflow: hidden; display: grid; place-items: center; color: var(--color-text); transition: filter 1.5s; }
  .saver.dim { filter: brightness(0.35); }
  .field { position: absolute; inset: 0; width: 100%; height: 100%; }
  .stage { position: relative; display: flex; flex-direction: column; align-items: center; gap: 6px; transition: transform 4s ease; }
  .digital { font-size: 40px; color: var(--color-accent-500); font-family: var(--font-heading, Georgia, serif); }
  .date { color: var(--color-neutral-600); text-transform: capitalize; }
  .side { position: absolute; width: 260px; opacity: .85; }
  .side.tl { left: 16px; top: 16px; }
  .side.bl { left: 16px; bottom: 16px; }
  .side.r { right: 16px; bottom: 16px; }
  .unlock { position: absolute; right: 16px; top: 16px; background: transparent; border: 1px solid var(--color-divider); border-radius: 10px; color: inherit; font-size: 20px; padding: 6px 10px; cursor: pointer; }
  @media (max-width: 900px) { .side { display: none; } }
</style>
