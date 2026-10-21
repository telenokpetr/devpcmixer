<script lang="ts">
  import { client } from '../client.svelte'
  import { faderRange } from '../faderRange'
  import type { AudioDeviceDef } from '../protocol'

  let { onclose, embedded = false }: { onclose: () => void; embedded?: boolean } = $props()

  const devices = $derived(client.devices)
  const audienceDeviceId = $derived(client.audienceDeviceId)
  const defaultDevice = $derived(client.defaultDevice)
  const selectedAudience = $derived(audienceDeviceId ?? '')

  function handleAudienceChange(e: Event) {
    const val = (e.target as HTMLSelectElement).value
    client.setAudienceDevice(val ? val : null)
  }

  function handleKeydown(e: KeyboardEvent) {
    if (e.key === 'Escape') onclose()
  }

  function deviceIcon(d: AudioDeviceDef): string {
    const n = d.name.toLowerCase()
    if (n.includes('cable') || n.includes('virtual') || n.includes('line')) return '🔌'
    if (n.includes('наушники') || n.includes('headphone') || n.includes('headset')) return '🎧'
    if (n.includes('nvidia') || n.includes('amd') || n.includes('display') || n.includes('hdmi')) return '📺'
    return '🔊'
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<div class="overlay" class:embedded onclick={() => { if (!embedded) onclose() }} role="presentation">
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="modal" onclick={e => e.stopPropagation()} role={embedded ? "region" : "dialog"} aria-modal={embedded ? undefined : true} tabindex="-1">
    <header class="modal-header">
      <div class="header-title">
        <h3>Аудиоустройства и маршрутизация</h3>
      </div>
      <button type="button" class="close-btn" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>

    <div class="modal-body">
      <label class="audience-label">Основной вывод ПК<select aria-label="Основной вывод ПК" value={defaultDevice?.id ?? ''} onchange={e => client.setDefaultDevice(e.currentTarget.value)}>{#each devices.filter(d => d.flow === 'render') as d}<option value={d.id}>{d.name}</option>{/each}</select></label>
      <!-- 1. Основное устройство вывода (Creator) -->
      <section class="device-section">
        <div class="section-head">
          <span class="section-title">Основное устройство (Creator)</span>
          <span class="section-desc muted">Звук в ваших наушниках/колонках. Управляет выводом Windows по умолчанию.</span>
        </div>

        <div class="device-list">
          {#each devices as d}
            <div class="device-card" class:active={d.isDefault}>
              <span class="dev-icon">{deviceIcon(d)}</span>
              <div class="dev-info">
                <div class="dev-name-row">
                  <span class="dev-name">{d.name}</span>
                  {#if d.isDefault}
                    <span class="badge default-badge">Основной ✓</span>
                  {/if}
                  {#if d.isDefaultCommunications && !d.isDefault}
                    <span class="badge comm-badge">Связь</span>
                  {/if}
                </div>
                {#if d.isDefault}
                  <div class="vol-row">
                    <span class="vol-label muted">Громкость: {Math.round(d.volume * 100)}%</span>
                    <input
                      use:faderRange={Math.round(d.volume * 100)}
                      type="range"
                      min="0"
                      max="100"
                      value={Math.round(d.volume * 100)}
                      aria-label="Громкость {d.name}"
                      oninput={e => client.setDeviceVolume(d.id, Number((e.target as HTMLInputElement).value))}
                    />
                  </div>
                {/if}
              </div>

              {#if !d.isDefault}
                <button
                  type="button"
                  class="select-btn"
                  onclick={() => client.setDefaultDevice(d.id)}
                >
                  Выбрать
                </button>
              {/if}
            </div>
          {/each}
        </div>
      </section>

      <!-- 2. Выход для зрителей (Audience) -->
      <section class="device-section">
        <div class="section-head">
          <span class="section-title">Выход для зрителей (Audience / OBS)</span>
          <span class="section-desc muted">
            Направляет микс зрителей на отдельный аудиовыход или виртуальный аудиокабель (например, VB-Audio Cable) для захвата в OBS.
          </span>
        </div>

        <div class="audience-box">
          <label class="audience-label">
            <span class="label-text">Устройство вывода Audience</span>
            <select value={selectedAudience} onchange={handleAudienceChange}>
              <option value="">Не назначен (зрители ничего не слышат)</option>
              {#each devices as d}
                <option value={d.id}>
                  {d.name}{d.name.toLowerCase().includes('cable') ? ' (Рекомендуется для OBS ⭐)' : ''}
                </option>
              {/each}
            </select>
          </label>

          {#if selectedAudience}
            <div class="audience-status" class:warn={client.audience && !client.audience.active}>
              <span class={client.audience?.active === false ? 'warn-dot' : 'ok-dot'}></span>
              <span class="status-text">
                {client.audience?.message ?? 'Запускаем выход Audience…'}
                {#if client.audience?.active}
                  В OBS добавьте источник «Захват входного звука» с устройством «CABLE Output».
                {/if}
              </span>
              <button type="button" class="clear-btn" onclick={() => client.setAudienceDevice(null)}>
                Отключить
              </button>
            </div>
          {:else}
            <p class="audience-hint muted">
              💡 Если у вас установлен <strong>VB-Audio Virtual Cable</strong>, выберите его здесь, а в OBS укажите «CABLE Output» источником звука.
            </p>
          {/if}
        </div>
      </section>
    </div>

    <footer class="modal-footer">
      <div class="spacer"></div>
      <button type="button" class="close-action-btn" onclick={onclose}>Готово</button>
    </footer>
  </div>
</div>

<style>
  .overlay {
    position: fixed; inset: 0; background: rgba(0, 0, 0, 0.75);
    display: flex; align-items: center; justify-content: center;
    z-index: 1000; padding: 16px; backdrop-filter: blur(4px);
  }
  .modal {
    background: var(--panel); border: 1px solid var(--line); border-radius: 16px;
    width: 100%; max-width: 580px; max-height: 90vh; display: flex; flex-direction: column;
    box-shadow: 0 12px 36px rgba(0, 0, 0, 0.6); overflow: hidden;
  }
  .modal-header {
    display: flex; align-items: center; justify-content: space-between;
    padding: 14px 18px; border-bottom: 1px solid var(--line);
  }
  .header-title h3 { margin: 0; font-size: 17px; font-weight: 600; }
  .close-btn {
    border: 0; background: transparent; color: var(--fg-muted);
    font-size: 16px; padding: 4px 8px; border-radius: 6px;
  }
  .close-btn:hover { color: var(--fg); background: var(--well); }

  .modal-body {
    padding: 18px; display: flex; flex-direction: column; gap: 20px;
    overflow-y: auto; max-height: calc(90vh - 120px);
  }

  .device-section { display: flex; flex-direction: column; gap: 10px; }
  .section-head { display: flex; flex-direction: column; gap: 2px; }
  .section-title { font-size: 13px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.5px; color: var(--fg); }
  .section-desc { font-size: 12px; }

  .device-list { display: flex; flex-direction: column; gap: 8px; }
  .device-card {
    background: var(--well); border: 1px solid var(--line); border-radius: 10px;
    padding: 10px 14px; display: flex; align-items: center; gap: 12px;
    transition: border-color 0.15s ease;
  }
  .device-card.active {
    border-color: var(--accent);
    background: linear-gradient(180deg, var(--well) 0%, rgba(var(--accent-rgb), 0.05) 100%);
  }
  .dev-icon { font-size: 20px; flex-shrink: 0; }
  .dev-info { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 4px; }
  .dev-name-row { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; }
  .dev-name { font-size: 13px; font-weight: 600; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

  .badge {
    font-size: 11px; padding: 2px 7px; border-radius: 6px; font-weight: 600;
  }
  .default-badge { background: rgba(var(--accent-rgb), 0.15); color: var(--accent); border: 1px solid rgba(var(--accent-rgb), 0.3); }
  .comm-badge { background: rgba(96, 165, 250, 0.15); color: #60a5fa; border: 1px solid rgba(96, 165, 250, 0.3); }

  .vol-row { display: flex; align-items: center; gap: 10px; margin-top: 4px; }
  .vol-label { font-size: 11px; min-width: 90px; }
  .vol-row input[type="range"] { flex: 1; accent-color: var(--accent); }

  .select-btn {
    padding: 6px 12px; font-size: 12px; border-radius: 8px;
    background: var(--panel); border: 1px solid var(--line);
  }
  .select-btn:hover { border-color: var(--fg-muted); }

  .audience-box {
    background: var(--well); border: 1px solid var(--line); border-radius: 10px;
    padding: 12px 14px; display: flex; flex-direction: column; gap: 10px;
  }
  .audience-label { display: flex; flex-direction: column; gap: 6px; }
  .label-text { font-size: 12px; font-weight: 500; color: var(--fg-muted); }

  .audience-status {
    display: flex; align-items: center; gap: 8px; padding: 8px 10px;
    background: rgba(70, 194, 138, 0.1); border: 1px solid rgba(70, 194, 138, 0.3);
    border-radius: 8px; font-size: 12px; color: var(--ok);
  }
  .warn-dot { width: 6px; height: 6px; border-radius: 50%; background: var(--warn, #e0a030); flex-shrink: 0; }
  .ok-dot { width: 6px; height: 6px; border-radius: 50%; background: var(--ok); flex-shrink: 0; }
  .status-text { flex: 1; }
  .clear-btn {
    background: transparent; border: 1px solid rgba(70, 194, 138, 0.4); color: var(--ok);
    font-size: 11px; padding: 3px 8px; border-radius: 6px;
  }
  .audience-hint { font-size: 12px; line-height: 1.4; }

  .modal-footer {
    display: flex; align-items: center; padding: 12px 18px; border-top: 1px solid var(--line);
  }
  .spacer { flex: 1; }
  .close-action-btn {
    background: var(--accent); color: var(--on-accent); font-weight: 600; border-color: var(--accent);
    padding: 8px 18px;
  }
</style>
