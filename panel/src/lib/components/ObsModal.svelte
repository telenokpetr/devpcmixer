<script lang="ts">
  import { client } from '../client.svelte'

  let { onclose, embedded = false }: { onclose: () => void; embedded?: boolean } = $props()

  const obs = $derived(client.obs)

  let url = $state('ws://localhost:4455')
  let password = $state('')

  function handleConnect(e: SubmitEvent) {
    e.preventDefault()
    client.connectObs(url.trim(), password)
  }

  function handleKeydown(e: KeyboardEvent) {
    if (e.key === 'Escape') onclose()
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<div class="overlay" class:embedded onclick={() => { if (!embedded) onclose() }} role="presentation">
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="modal" onclick={e => e.stopPropagation()} role={embedded ? "region" : "dialog"} aria-modal={embedded ? undefined : true} tabindex="-1">
    <header class="modal-header">
      <div class="header-title">
        <h3>OBS Studio</h3>
        <span class="status-badge" class:connected={obs?.connected}>
          {obs?.connected ? 'Подключено' : 'Не подключено'}
        </span>
      </div>
      <button type="button" class="close-btn" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>

    <div class="modal-body">
      {#if obs?.connected}
        <div class="obs-status-cards">
          <div class="status-card" class:active={obs.streaming}>
            <span class="card-icon">📡</span>
            <div class="card-info">
              <span class="card-title">Трансляция</span>
              <span class="card-sub">{obs.streaming ? 'В эфире' : 'Остановлена'}</span>
            </div>
            <button
              type="button"
              class="quick-btn"
              class:on={obs.streaming}
              onclick={() => client.runActionDirect('obs:stream_toggle')}
            >
              {obs.streaming ? 'Стоп' : 'Старт'}
            </button>
          </div>

          <div class="status-card" class:active={obs.recording}>
            <span class="card-icon">⏺️</span>
            <div class="card-info">
              <span class="card-title">Запись</span>
              <span class="card-sub">{obs.recording ? 'Идёт запись' : 'Остановлена'}</span>
            </div>
            <button
              type="button"
              class="quick-btn record"
              class:on={obs.recording}
              onclick={() => client.runActionDirect('obs:record_toggle')}
            >
              {obs.recording ? 'Стоп' : 'Старт'}
            </button>
          </div>
        </div>

        {#if obs.scenes && obs.scenes.length > 0}
          <div class="scenes-section">
            <span class="section-title">Сцены</span>
            <div class="scenes-list">
              {#each obs.scenes as sc}
                <button
                  type="button"
                  class="scene-btn"
                  class:active={obs.currentScene === sc}
                  onclick={() => client.runActionDirect('obs:scene_switch', { scene: sc })}
                >
                  {sc}
                </button>
              {/each}
            </div>
          </div>
        {/if}
      {/if}

      <form class="connect-form" onsubmit={handleConnect}>
        <span class="section-title">Параметры подключения (WebSocket v5)</span>
        <label>
          <span class="label-text">Адрес OBS WebSocket</span>
          <input type="text" bind:value={url} placeholder="ws://localhost:4455" required />
        </label>
        <label>
          <span class="label-text">Пароль (если включена аутентификация в OBS)</span>
          <input type="password" bind:value={password} placeholder="Оставьте пустым, если без пароля" />
        </label>
        <div class="actions-row">
          <button type="submit" class="connect-btn">
            {obs?.connected ? 'Переподключить' : 'Подключиться к OBS'}
          </button>
        </div>
      </form>
    </div>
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
    width: 100%; max-width: 480px; display: flex; flex-direction: column;
    box-shadow: 0 12px 36px rgba(0, 0, 0, 0.6); overflow: hidden;
  }
  .modal-header {
    display: flex; align-items: center; justify-content: space-between;
    padding: 14px 18px; border-bottom: 1px solid var(--line);
  }
  .header-title { display: flex; align-items: center; gap: 10px; }
  .header-title h3 { margin: 0; font-size: 17px; font-weight: 600; }
  .status-badge {
    font-size: 11px; padding: 3px 8px; border-radius: 6px;
    background: var(--well); color: var(--fg-muted); border: 1px solid var(--line);
  }
  .status-badge.connected {
    background: rgba(70, 194, 138, 0.15); color: var(--ok); border-color: rgba(70, 194, 138, 0.3);
  }
  .close-btn {
    border: 0; background: transparent; color: var(--fg-muted);
    font-size: 16px; padding: 4px 8px; border-radius: 6px;
  }
  .close-btn:hover { color: var(--fg); background: var(--well); }

  .modal-body { padding: 18px; display: flex; flex-direction: column; gap: 16px; }

  .obs-status-cards { display: grid; grid-template-columns: 1fr 1fr; gap: 10px; }
  .status-card {
    background: var(--well); border: 1px solid var(--line); border-radius: 10px;
    padding: 10px 12px; display: flex; align-items: center; gap: 10px;
  }
  .status-card.active { border-color: var(--accent); }
  .card-icon { font-size: 18px; }
  .card-info { display: flex; flex-direction: column; flex: 1; min-width: 0; }
  .card-title { font-size: 12px; font-weight: 500; }
  .card-sub { font-size: 11px; color: var(--fg-muted); }
  .quick-btn { padding: 6px 10px; font-size: 12px; }
  .quick-btn.on { background: var(--accent); color: var(--on-accent); font-weight: 600; border-color: var(--accent); }
  .quick-btn.record.on { background: var(--danger); color: #fff; border-color: var(--danger); }

  .scenes-section {
    display: flex; flex-direction: column; gap: 8px; padding: 12px;
    background: var(--well); border-radius: 10px; border: 1px solid var(--line);
  }
  .section-title { font-size: 12px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.5px; color: var(--fg-muted); }
  .scenes-list { display: flex; flex-wrap: wrap; gap: 6px; }
  .scene-btn { font-size: 12px; padding: 6px 10px; border-radius: 8px; }
  .scene-btn.active { background: var(--accent); color: var(--on-accent); font-weight: 600; border-color: var(--accent); }

  .connect-form { display: flex; flex-direction: column; gap: 10px; }
  .label-text { font-size: 12px; color: var(--fg-muted); margin-bottom: 4px; display: block; }
  .actions-row { display: flex; justify-content: flex-end; margin-top: 4px; }
  .connect-btn { background: var(--panel); border: 1px solid var(--accent); color: var(--accent); font-weight: 600; }
  .connect-btn:hover { background: rgba(var(--accent-rgb), 0.1); }
</style>
