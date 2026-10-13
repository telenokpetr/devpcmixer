<script lang="ts">
  import { levelColor } from '../format'

  let { value, label = '', trailing = '', warn = 70, crit = 90 }:
    { value: number | null | undefined; label?: string; trailing?: string; warn?: number; crit?: number } = $props()

  const pct = $derived(value === null || value === undefined ? 0 : Math.min(100, Math.max(0, value)))
</script>

<div class="bar">
  {#if label || trailing}
    <div class="caption"><span>{label}</span><span class="num">{trailing}</span></div>
  {/if}
  <div class="track"><div class="fill" style:width="{pct}%" style:background={levelColor(value, warn, crit)}></div></div>
</div>

<style>
  .bar { display: flex; flex-direction: column; gap: 4px; }
  .caption { display: flex; justify-content: space-between; font-size: 13px; color: var(--fg-muted); }
  .track { height: 6px; border-radius: 3px; background: var(--well); overflow: hidden; }
  .fill { height: 100%; border-radius: 3px; transition: width 400ms ease; }
</style>
