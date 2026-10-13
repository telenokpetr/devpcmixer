<script lang="ts">
  import type { TrackSlot } from '../protocol'
  import { client } from '../client.svelte'
  import Fader from './Fader.svelte'

  let { track }: { track: TrackSlot } = $props()

  const channel = $derived(track.channel ? client.channelState(track.channel) : undefined)
  const mix = $derived(client.mixer?.activeMix ?? 'creator')
  const level = $derived(track.channel ? client.vu[track.channel] ?? 0 : 0)

  const value = $derived(channel ? (mix === 'creator' ? channel.creator : channel.audience) : 0)
  const muted = $derived(channel ? (mix === 'creator' ? channel.creatorMuted : channel.audienceMuted) || !!client.mixer?.muteAll : false)
  const empty = $derived(!track.channel)
  const unavailable = $derived(!!channel && !channel.available)
  const color = $derived(track.color || 'var(--accent)')
</script>

<div class="slot" class:empty class:unavailable style:--vu={color}>
  {#if empty}
    <span class="muted-text">пусто</span>
  {:else}
    <div class="head">
      <span class="icon">{track.icon}</span>
      <span class="name">{track.name}</span>
    </div>

    <div class="body">
      <div class="vu" aria-hidden="true">
        <div class="vu-bar" style:clip-path="inset({100 - level}% 0 0 0)"></div>
      </div>
      <Fader
        {value}
        {color}
        {muted}
        disabled={!channel || unavailable}
        label="Громкость {track.name}"
        onchange={v => client.setVolume(track.channel!, mix, v)}
        onstart={() => client.beginDrag(track.channel!)}
        onend={() => client.endDrag(track.channel!)}
      />
    </div>

    <div class="foot">
      <span class="pct num">{unavailable ? 'нет' : `${value}%`}</span>
      <button
        class="mute"
        class:on={muted}
        disabled={!channel || unavailable}
        aria-pressed={muted}
        aria-label="Выключить звук {track.name}"
        onclick={() => client.setMute(track.channel!, mix, !(mix === 'creator' ? channel!.creatorMuted : channel!.audienceMuted))}
      >{muted ? 'MUTE' : 'M'}</button>
    </div>
  {/if}
</div>

<style>
  .slot {
    background: var(--panel); border: 1px solid var(--line); border-radius: 14px;
    padding: 10px; display: flex; flex-direction: column; gap: 8px; min-height: 240px; min-width: 0;
  }
  .slot.empty { align-items: center; justify-content: center; border-style: dashed; }
  .muted-text { color: var(--fg-muted); }
  .head { display: flex; align-items: center; gap: 8px; min-width: 0; }
  .icon { font-size: 20px; }
  .name { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

  .body { flex: 1; display: flex; justify-content: center; gap: 8px; min-height: 140px; }
  .body :global(.fader) { max-width: 104px; }
  .vu { width: 12px; border-radius: 6px; background: var(--well); border: 1px solid var(--line); overflow: hidden; position: relative; }
  .vu-bar {
    position: absolute; inset: 0;
    background: linear-gradient(to top, var(--ok) 0 62%, var(--accent) 62% 86%, var(--danger) 86% 100%);
    transition: clip-path 40ms linear;
  }

  .foot { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
  .pct { font-size: 18px; font-weight: 300; }
  .num { font-variant-numeric: tabular-nums; }
  .mute { min-width: 48px; padding: 6px 10px; font-weight: 500; font-size: 13px; }
  .mute.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .unavailable { opacity: 0.6; }
</style>
