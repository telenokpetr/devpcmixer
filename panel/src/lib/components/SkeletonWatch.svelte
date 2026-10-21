<script lang="ts">
  import { onMount } from 'svelte'
  import { watchGeo, gearRotations, steamSkin, gshock, gshockIndex, numeralPositions, hms, variantOf, steamId, themeVars, varsToStyle, type Numerals } from '../steampunk'

  let { theme = 'brass', numerals = 'roman', tz = '', strap = false, size = 320, seconds = true }: {
    theme?: string; numerals?: Numerals; tz?: string; strap?: boolean; size?: number; seconds?: boolean
  } = $props()

  let t = $state(Date.now())
  onMount(() => {
    let raf = 0
    const tick = () => { t = Date.now(); raf = requestAnimationFrame(tick) }
    raf = requestAnimationFrame(tick)
    return () => cancelAnimationFrame(raf)
  })

  const id = $derived(steamId(theme))
  const variant = $derived(variantOf(id))
  const style = $derived(varsToStyle(themeVars(id)))
  const geo = watchGeo()
  const tm = $derived(hms(tz, t))
  const hAng = $derived(((tm[0] % 12) + tm[1] / 60 + tm[2] / 3600) * 30)
  const mAng = $derived((tm[1] + tm[2] / 60) * 6)
  const sAng = $derived(tm[2] * 6)
  const rots = $derived(gearRotations(geo.defs, tm[2] * 6))
  const skin = $derived(steamSkin(id, new Date(t)))
  const gs = $derived(gshock(gshockIndex(id), id, tm[0], tm[1], Math.floor(tm[2]), new Date(t)))
  const nums = $derived(numeralPositions(numerals, id))
  const balance = $derived(Math.sin(t / 250) * 150)
  type Hall = { svg(hour: number): string; title(hour: number): string }
  const hall = (window as unknown as { DeckPanelHalloween?: Hall }).DeckPanelHalloween
  const hour = $derived(new Date(t).getHours())
  const poster = $derived(hall?.svg(hour) ?? '')
  const posterTitle = $derived(hall?.title(hour) ?? '')
</script>

<div class="watch" style="{style};width:{size}px;height:{size}px" aria-hidden="true">
  <svg viewBox="-320 -320 640 640" width={size} height={size}>
    {#if strap}
      <path d="M-70 -300 L-60 -420 H60 L70 -300Z M-70 300 L-60 420 H60 L70 300Z" fill="var(--color-neutral-300)" opacity=".6" />
    {/if}
    {#if variant === 'steampunk'}
      <circle r="300" fill="var(--color-accent-300)" stroke="var(--color-accent-600)" stroke-width="3" />
      {#each geo.rivets as r}<circle cx={r.x} cy={r.y} r="4" fill="var(--color-accent-600)" />{/each}
      <circle r="270" fill="var(--wf, var(--color-bg))" stroke="var(--color-accent-500)" stroke-width="2" />
      {#if id === 'halloween'}
        <clipPath id="hall-clip"><circle r="268" /></clipPath>
        <g aria-hidden="true" clip-path="url(#hall-clip)">{@html poster}</g>
        <text y="138" text-anchor="middle" font-size="15" letter-spacing="1.5" fill="#ffb347" opacity=".9" font-family="var(--font-heading, serif)">{posterTitle}</text>
      {/if}
      {#each skin.sd as s}<path d={s.d} stroke={s.s} stroke-width={s.w} opacity={s.o} fill={s.f} />{/each}
      {#each geo.defs as g, i}
        <g transform="translate({g.x} {g.y}) rotate({rots[i]})" fill="var(--color-accent-600)" opacity=".75">
          <path d={g.outline} /><path d={g.rings} fill="var(--wf, var(--color-bg))" fill-rule="evenodd" /><path d={g.spokes} />
          <circle r={g.dot} fill="var(--color-accent-800)" />
        </g>
      {/each}
      <g transform="translate(80 70) rotate({balance})" fill="none" stroke="var(--color-accent-500)" stroke-width="2">
        <circle r="34" /><path d={geo.spiral} stroke-width="1" />
      </g>
      <path d={geo.ticksMinor} stroke="var(--wl, var(--color-accent-700))" stroke-width="1" />
      <path d={geo.ticksMajor} stroke="var(--wl, var(--color-accent-500))" stroke-width="2.5" />
      {#each nums as n}
        <text x={n.x} y={n.y} text-anchor="middle" dominant-baseline="central" font-size="30" fill="var(--wt, var(--color-accent-800))" font-family="var(--font-heading, serif)">{n.label}</text>
      {/each}
      {#each skin.st as s}
        <foreignObject width="260" height="40" transform={s.tr} x="-130" y="-20"><div style={s.s}>{s.t}</div></foreignObject>
      {/each}
      <g filter="var(--wg, none)">
        <g transform="rotate({hAng})"><path d={skin.hourD} fill="var(--whf, var(--color-accent-800))" stroke="var(--wh, var(--color-accent-900))" stroke-width="1.5" /><path d={skin.hourD2} fill="none" stroke="var(--wh, var(--color-accent-900))" /></g>
        <g transform="rotate({mAng})"><path d={skin.minuteD} fill="var(--whf, var(--color-accent-800))" stroke="var(--wh, var(--color-accent-900))" stroke-width="1.5" /><path d={skin.minuteD2} fill="none" stroke="var(--wh, var(--color-accent-900))" /></g>
      </g>
      {#if seconds}
        <g transform="rotate({sAng})"><path d="M0 40V-230" stroke="var(--wa, var(--color-accent-2))" stroke-width="2" /><circle r="8" fill="var(--wa, var(--color-accent-2))" /></g>
      {/if}
      <circle r="6" fill="var(--color-accent-900)" />
    {:else}
      <path d={gs.octO} fill="var(--gb, #2a2b2e)" stroke="var(--gbs, #5b5d63)" stroke-width="3" />
      <path d={gs.octI} fill="var(--gb2, #18191b)" />
      {#each gs.bolts as b}<circle transform={b} r="7" fill="var(--gbs, #5b5d63)" />{/each}
      <circle r="240" fill="var(--gd, #101113)" />
      {#each gs.deco as d}<path d={d.d} stroke={d.s} stroke-width={d.w} opacity={d.o} fill={d.f} />{/each}
      {#each gs.dots as d}<circle cx={d.x} cy={d.y} r={d.r} fill={d.c} opacity=".5" />{/each}
      {#each gs.idx as i}<line x1={i.x1} y1={i.y1} x2={i.x2} y2={i.y2} stroke={i.c} stroke-width={i.w} stroke-linecap="butt" />{/each}
      <g transform="translate(-98 40)"><circle r="62" fill="rgba(0,0,0,.4)" /><path d={gs.subTicks} stroke="#d9dfd8" stroke-width="2" />
        <g transform={gs.subT}><path d="M0 8V-50" stroke={gs.acc} stroke-width="3" /></g></g>
      {#each gs.deco2 as d}<path d={d.d} stroke={d.s} stroke-width={d.w} opacity={d.o} fill={d.f} />{/each}
      <g transform="translate(30 -10)"><rect x="-76" y="-30" width="150" height="62" rx="6" fill="#0a0b0b" />
        {#each gs.segs as s}<path d={s.d} fill={s.f} />{/each}
        <text x="0" y="-38" text-anchor="middle" font-size="12" fill="var(--gl,#d9dfd8)">{gs.dateTxt}</text></g>
      <g transform="rotate({hAng})"><path d="M-9 20 H9 V-120 L0 -134 L-9 -120Z" fill="var(--gh, #e9eaec)" stroke="var(--ghs, #222)" /></g>
      <g transform="rotate({mAng})"><path d="M-7 24 H7 V-190 L0 -206 L-7 -190Z" fill="var(--gh, #e9eaec)" stroke="var(--ghs, #222)" /></g>
      <circle r="8" fill="var(--gbs, #5b5d63)" />
    {/if}
  </svg>
</div>

<style>
  .watch { display: inline-block; font-family: var(--font-heading, Georgia, serif); }
  svg { display: block; overflow: visible; }
</style>
