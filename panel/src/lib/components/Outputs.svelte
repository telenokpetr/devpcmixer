<script lang="ts">
  import { client } from '../client.svelte'

  // Основной выход (устройство Windows по умолчанию) идёт первым, дополнительные следом
  const outputs = $derived(
    client.devices
      .filter(d => d.flow === 'render')
      .toSorted((a, b) => Number(b.isDefault) - Number(a.isDefault)),
  )
</script>

{#if outputs.length > 0}
  <section class="outputs" aria-label="Устройства вывода">
    {#each outputs as d (d.id)}
      <div class="out" class:main={d.isDefault}>
        <div class="head">
          <span class="name" title={d.name}>{d.isDefault ? 'Основной' : 'Дополнительный'}: {d.name}</span>
          {#if d.id === client.audienceDeviceId}<span class="tag" title="Сюда идёт микс для зрителей">Audience</span>{/if}
        </div>
        <div class="row">
          <button
            type="button" class="mute" class:on={d.muted}
            aria-pressed={d.muted} aria-label={d.muted ? 'Включить звук' : 'Выключить звук'}
            onclick={() => client.setDeviceVolume(d.id, Math.round(d.volume * 100), !d.muted)}
          >M</button>
          <input
            type="range" min="0" max="100" step="1"
            value={Math.round(d.volume * 100)}
            aria-label="Громкость {d.name}"
            oninput={e => client.setDeviceVolume(d.id, Number((e.target as HTMLInputElement).value))}
          />
          <span class="vol num">{Math.round(d.volume * 100)}%</span>
          {#if !d.isDefault}
            <button type="button" class="make-main" title="Сделать основным устройством вывода" onclick={() => client.setDefaultDevice(d.id)}>Сделать основным</button>
          {/if}
        </div>
      </div>
    {/each}
  </section>
{/if}

<style>
  .outputs { display: flex; flex-wrap: wrap; gap: 10px; padding: 0 16px 10px; }
  .out {
    flex: 1 1 280px; min-width: 0; display: flex; flex-direction: column; gap: 6px;
    background: var(--panel); border: 1px solid var(--line); border-radius: 12px; padding: 8px 12px;
  }
  .out.main { border-color: var(--accent); }
  .head { display: flex; align-items: center; gap: 8px; min-width: 0; font-size: 13px; }
  .name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 500; }
  .tag { font-size: 11px; padding: 1px 6px; border-radius: 6px; background: var(--well); color: var(--fg-muted); flex-shrink: 0; }
  .row { display: flex; align-items: center; gap: 10px; }
  .row input[type='range'] { flex: 1; min-width: 80px; height: 32px; accent-color: var(--accent); }
  .vol { min-width: 3.2em; text-align: right; font-size: 14px; font-weight: 500; }
  .num { font-variant-numeric: tabular-nums; }
  .mute, .make-main {
    height: 36px; border-radius: 10px; border: 1px solid var(--line); background: var(--well); color: var(--fg); cursor: pointer;
  }
  .mute { min-width: 36px; font-weight: 700; }
  .mute.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .make-main { padding: 0 10px; font-size: 12px; white-space: nowrap; }
</style>
