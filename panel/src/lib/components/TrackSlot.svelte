<script lang="ts">
  import type { TrackSlot } from '../protocol'

  let { track, mix, muteAll }: { track: TrackSlot; mix: 'creator' | 'audience'; muteAll: boolean } = $props()

  // Этап 0: уровни фиктивные, реальные придут от аудиопровайдера на этапе 1.
  const creator = 0
  const audience = 0
  const empty = $derived(!track.channel)
</script>

<div class="slot" class:empty style:--vu={track.color || 'var(--accent)'}>
  {#if empty}
    <span class="muted">пусто</span>
  {:else}
    <div class="head">
      <span class="icon">{track.icon}</span>
      <span class="name">{track.name}</span>
    </div>
    <div class="meters">
      <div class="meter" class:fg={mix === 'creator'} class:muted-bar={muteAll}>
        <div class="fill" style:height="{creator}%"></div>
      </div>
      <div class="meter" class:fg={mix === 'audience'} class:muted-bar={muteAll}>
        <div class="fill" style:height="{audience}%"></div>
      </div>
    </div>
    <div class="vol">
      <span>{creator}%</span><span>{audience}%</span>
    </div>
  {/if}
</div>

<style>
  .slot {
    background: var(--panel); border: 1px solid var(--line); border-radius: 12px;
    padding: 10px; display: flex; flex-direction: column; gap: 8px; min-height: 160px;
  }
  .slot.empty { align-items: center; justify-content: center; border-style: dashed; }
  .head { display: flex; align-items: center; gap: 8px; }
  .icon { font-size: 22px; }
  .name { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .meters { flex: 1; display: flex; gap: 6px; }
  .meter { flex: 1; background: var(--well); border-radius: 6px; display: flex; align-items: flex-end; overflow: hidden; opacity: 0.45; }
  .meter.fg { opacity: 1; }
  .meter.muted-bar { outline: 2px solid var(--danger); }
  .fill { width: 100%; background: var(--vu); transition: height 60ms linear; }
  .vol { display: flex; justify-content: space-between; font-size: 12px; color: var(--fg-muted); font-variant-numeric: tabular-nums; }
</style>
