<script lang="ts">
  import { spokenClock } from '../spokenClock.svelte'
  const active = $derived(spokenClock.state.enabled && spokenClock.state.ready)
</script>

<div class="clock-voice">
  <button type="button" class:active aria-pressed={active} aria-label={active ? 'Выключить озвучку часов' : 'Включить озвучку часов'} title={spokenClock.state.error || 'Местное время каждый час с 08:00 до 22:00. В 08:00 и 20:00 — также погода. Английский и испанский чередуются по часам и меняются местами ежедневно.'} onclick={() => spokenClock.toggle()}>
    <svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path d="M11 5 6 9H3v6h3l5 4V5Z"/>{#if active}<path d="M15 8a6 6 0 0 1 0 8m3-11a10 10 0 0 1 0 14"/>{:else}<path d="m16 9 5 6m0-6-5 6"/>{/if}</svg>
    {active ? 'Голос: вкл' : 'Включить голос'}
  </button>
  <button type="button" aria-label="Послушать пример озвучки часов" title="Пример: английский и испанский по очереди" onclick={() => spokenClock.preview()}>▶</button>
</div>

<style>
  .clock-voice { display: flex; align-items: center; gap: 4px; }
  button { display: inline-flex; align-items: center; justify-content: center; gap: 8px; min-height: 40px; padding: 8px 12px; border: 1px solid var(--border, #3b3545); border-radius: 10px; background: var(--surface, #25222e); color: var(--muted, #bab3c7); font: inherit; cursor: pointer; white-space: nowrap; }
  button.active { color: #d5afff; border-color: #8950c8; }
  button:hover { border-color: #b087e8; }
</style>
