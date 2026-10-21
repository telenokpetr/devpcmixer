<script lang="ts">
  import { onMount } from 'svelte'
  import { nixieCells, glowOf, steamId, hms } from '../steampunk'

  let { theme = 'brass', tz = '', size = 56, seconds = false }: { theme?: string; tz?: string; size?: number; seconds?: boolean } = $props()

  let now = $state(Date.now())
  onMount(() => { const i = setInterval(() => (now = Date.now()), 500); return () => clearInterval(i) })

  const glow = $derived(glowOf(steamId(theme)))
  const cells = $derived.by(() => {
    const [h, m, s] = hms(tz, now), p = (n: number) => String(Math.floor(n)).padStart(2, '0')
    return nixieCells(`${p(h)}:${p(m)}${seconds ? ':' + p(s) : ''}`)
  })
</script>

<div class="nixie" style="--glow:{glow};--u:{size}px" aria-hidden="true">
  {#each cells as c}
    {#if c.colon}
      <span class="colon"><i></i><i></i></span>
    {:else}
      <span class="tube">
        <span class="ghost">8</span>
        <span class="digit">{c.ch}</span>
        <span class="mesh"></span>
        <span class="cap"></span>
      </span>
    {/if}
  {/each}
</div>

<style>
  .nixie { display: inline-flex; align-items: center; gap: calc(var(--u) * 0.12); }
  .tube { position: relative; width: calc(var(--u) * 0.8); height: calc(var(--u) * 1.5); border-radius: calc(var(--u) * 0.4) calc(var(--u) * 0.4) calc(var(--u) * 0.1) calc(var(--u) * 0.1);
    background: radial-gradient(ellipse at 50% 40%, rgba(255,255,255,0.06), rgba(0,0,0,0.55)), #120c08; border: 1px solid rgba(255,255,255,0.14);
    display: grid; place-items: center; overflow: hidden; box-shadow: inset 0 0 calc(var(--u) * 0.3) rgba(0,0,0,0.8), 0 0 calc(var(--u) * 0.25) color-mix(in srgb, var(--glow) 25%, transparent); }
  .ghost, .digit { position: absolute; font-family: 'Courier New', monospace; font-weight: 700; font-size: calc(var(--u) * 1.1); line-height: 1; }
  .ghost { color: color-mix(in srgb, var(--glow) 10%, transparent); }
  .digit { color: var(--glow); text-shadow: 0 0 calc(var(--u) * 0.12) var(--glow), 0 0 calc(var(--u) * 0.4) var(--glow); }
  .mesh { position: absolute; inset: 0; background: repeating-linear-gradient(45deg, transparent 0 3px, rgba(255,255,255,0.05) 3px 4px); }
  .cap { position: absolute; left: 0; right: 0; bottom: 0; height: calc(var(--u) * 0.16); background: linear-gradient(#b08040, #5e4423); }
  .colon { display: flex; flex-direction: column; gap: calc(var(--u) * 0.3); }
  .colon i { width: calc(var(--u) * 0.1); height: calc(var(--u) * 0.1); border-radius: 50%; background: var(--glow); box-shadow: 0 0 calc(var(--u) * 0.2) var(--glow); }
</style>
