<script lang="ts">
  import { client } from '../client.svelte'
  import type { TrackSlot } from '../protocol'
  import { processKey } from '../format'

  let {
    track,
    pageId,
    onclose,
  }: {
    track: TrackSlot
    pageId: string
    onclose: () => void
  } = $props()

  const AUDIO_CHANNELS = [
    { id: 'game', name: 'Game', desc: 'Игры', icon: '🎮', color: '#ffc83d' },
    { id: 'chat', name: 'Chat', desc: 'Голосовые чаты (Discord, Telegram)', icon: '💬', color: '#3b82f6' },
    { id: 'music', name: 'Music', desc: 'Музыка и плееры', icon: '🎵', color: '#22c55e' },
    { id: 'system', name: 'System', desc: 'Звуки системы', icon: '🔔', color: '#a855f7' },
    { id: 'aux', name: 'Aux', desc: 'Дополнительные источники', icon: '📻', color: '#06b6d4' },
    { id: 'mic', name: 'Microphone', desc: 'Микрофон', icon: '🎙️', color: '#ec4899' },
    { id: 'linein', name: 'Line In', desc: 'Линейный вход', icon: '🎛️', color: '#eab308' },
  ]

  const SYSTEM_METRICS = [
    { id: 'metric:cpu.load', name: 'Загрузка CPU', desc: 'Общая нагрузка процессора (%)', icon: '⚡', color: '#3b82f6' },
    { id: 'metric:cpu.temp', name: 'Температура CPU', desc: 'Датчик нагрева CPU (°C)', icon: '🌡️', color: '#ef4444' },
    { id: 'metric:gpu.load', name: 'Загрузка GPU', desc: 'Нагрузка видеокарты (%)', icon: '🎮', color: '#8b5cf6' },
    { id: 'metric:gpu.temp', name: 'Температура GPU', desc: 'Нагрев видеокарты (°C)', icon: '🔥', color: '#f97316' },
    { id: 'metric:ram.load', name: 'Загрузка RAM', desc: 'Процент занятой памяти (%)', icon: '🧠', color: '#06b6d4' },
    { id: 'metric:ram.free', name: 'Свободно RAM', desc: 'Свободная память (ГБ)', icon: '💾', color: '#22c55e' },
    { id: 'metric:ram.used', name: 'Занято RAM', desc: 'Занятая память (ГБ)', icon: '💾', color: '#10b981' },
    { id: 'metric:disk.activity', name: 'Активность диска', desc: 'Время активности накопителей (%)', icon: '💿', color: '#eab308' },
    { id: 'metric:net.down', name: 'Сеть: Загрузка', desc: 'Входящий трафик (Download)', icon: '📥', color: '#6366f1' },
    { id: 'metric:net.up', name: 'Сеть: Отдача', desc: 'Исходящий трафик (Upload)', icon: '📤', color: '#ec4899' },
  ]

  const COLOR_PALETTE = [
    '#ffc83d', '#3b82f6', '#22c55e', '#ef4444',
    '#8b5cf6', '#ec4899', '#06b6d4', '#f97316', '#eab308'
  ]

  // svelte-ignore state_referenced_locally
  let selectedMode = $state<'audio' | 'app' | 'metric'>(track.channel?.startsWith('metric:') ? 'metric' : track.channel?.startsWith('app:') ? 'app' : 'audio')
  // svelte-ignore state_referenced_locally
  let selectedChannel = $state(track.channel ?? '')
  // svelte-ignore state_referenced_locally
  let name = $state(track.name ?? '')
  // svelte-ignore state_referenced_locally
  let icon = $state(track.icon ?? '')
  // svelte-ignore state_referenced_locally
  let color = $state(track.color ?? '#ffc83d')

  function selectPreset(item: { id: string; name: string; icon: string; color: string }) {
    selectedChannel = item.id
    name = item.name
    icon = item.icon
    color = item.color
  }

  // Приложения, которые сейчас играют, плюс уже выбранное (даже если оно закрыто)
  const runningApps = $derived(client.mixer?.apps ?? [])
  const appChoices = $derived.by(() => {
    const list = runningApps.map(a => ({ process: a.process, name: a.name, active: a.active }))
    const chosen = selectedChannel.startsWith('app:') ? selectedChannel.slice('app:'.length) : ''
    if (chosen && !list.some(a => processKey(a.process) === chosen)) list.push({ process: chosen, name: chosen, active: false })
    return list
  })
  let manualProcess = $state('')

  function selectApp(a: { process: string; name: string }) {
    selectedChannel = 'app:' + processKey(a.process)
    name = a.name
    icon = '🖥️'
    color = '#06b6d4'
  }

  function addManual() {
    const p = processKey(manualProcess)
    if (!p) return
    selectApp({ process: p, name: manualProcess.trim().replace(/\.exe$/i, '') })
    manualProcess = ''
  }

  function handleSave(e: SubmitEvent) {
    e.preventDefault()
    client.setTrackSlot(
      pageId,
      track.index,
      selectedChannel || null,
      name.trim(),
      icon.trim(),
      color.trim()
    )
    onclose()
  }

  function handleClear() {
    client.setTrackSlot(pageId, track.index, null, '', '', '')
    onclose()
  }

  function handleKeydown(e: KeyboardEvent) {
    if (e.key === 'Escape') onclose()
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<div class="overlay" onclick={onclose} role="presentation">
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="modal" onclick={e => e.stopPropagation()} role="dialog" aria-modal="true" tabindex="-1">
    <header class="modal-header">
      <div class="header-title">
        <h3>Настройка трека {track.index + 1}</h3>
        <span class="muted">Энкодер и индикатор колонки микшера</span>
      </div>
      <button type="button" class="close-btn" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>

    <div class="mode-tabs" role="tablist">
      <button
        type="button"
        class="tab"
        class:active={selectedMode === 'audio'}
        onclick={() => (selectedMode = 'audio')}
      >
        🔊 Аудиоканал
      </button>
      <button
        type="button"
        class="tab"
        class:active={selectedMode === 'app'}
        onclick={() => (selectedMode = 'app')}
      >
        🖥️ Приложение
      </button>
      <button
        type="button"
        class="tab"
        class:active={selectedMode === 'metric'}
        onclick={() => (selectedMode = 'metric')}
      >
        📊 Датчик системы (Метрика)
      </button>
    </div>

    <form onsubmit={handleSave} class="modal-form">
      <div class="presets-section">
        <div class="section-label">Выберите назначение:</div>
        <div class="presets-grid">
          {#if selectedMode === 'audio'}
            {#each AUDIO_CHANNELS as ch}
              <button
                type="button"
                class="preset-card"
                class:selected={selectedChannel === ch.id}
                onclick={() => selectPreset(ch)}
              >
                <span class="preset-icon">{ch.icon}</span>
                <div class="preset-info">
                  <div class="preset-title">{ch.name}</div>
                  <div class="preset-desc muted">{ch.desc}</div>
                </div>
                <span class="preset-color-dot" style:background={ch.color}></span>
              </button>
            {/each}
          {:else if selectedMode === 'app'}
            {#each appChoices as a (a.process)}
              <button
                type="button"
                class="preset-card"
                class:selected={selectedChannel === 'app:' + processKey(a.process)}
                onclick={() => selectApp(a)}
              >
                <span class="preset-icon">🖥️</span>
                <div class="preset-info">
                  <div class="preset-title">{a.name}</div>
                  <div class="preset-desc muted">{a.process}{a.active ? '' : ' · не играет'}</div>
                </div>
              </button>
            {/each}
            {#if appChoices.length === 0}
              <p class="muted">Сейчас нет приложений со звуком. Запустите приложение или введите имя процесса ниже.</p>
            {/if}
            <div class="manual">
              <input bind:value={manualProcess} placeholder="Имя процесса, например opera" autocapitalize="off" spellcheck="false"
                onkeydown={e => { if (e.key === 'Enter') { e.preventDefault(); addManual() } }} />
              <button type="button" onclick={addManual}>Добавить</button>
            </div>
          {:else}
            {#each SYSTEM_METRICS as m}
              <button
                type="button"
                class="preset-card"
                class:selected={selectedChannel === m.id}
                onclick={() => selectPreset(m)}
              >
                <span class="preset-icon">{m.icon}</span>
                <div class="preset-info">
                  <div class="preset-title">{m.name}</div>
                  <div class="preset-desc muted">{m.desc}</div>
                </div>
                <span class="preset-color-dot" style:background={m.color}></span>
              </button>
            {/each}
          {/if}
        </div>
      </div>

      <div class="details-section">
        <div class="row">
          <div class="field flex-2">
            <label for="track-name">Название</label>
            <input
              id="track-name"
              type="text"
              bind:value={name}
              placeholder="Game, GPU, CPU..."
              required
            />
          </div>
          <div class="field flex-1">
            <label for="track-icon">Иконка</label>
            <input
              id="track-icon"
              type="text"
              bind:value={icon}
              placeholder="🎮, 🔥, ⚡..."
              maxlength="4"
            />
          </div>
        </div>

        <div class="field">
          <label for="track-color">Цвет индикатора (VU / датчика)</label>
          <div class="color-picker-row">
            <div class="palette">
              {#each COLOR_PALETTE as c}
                <button
                  type="button"
                  class="palette-btn"
                  class:selected={color.toLowerCase() === c.toLowerCase()}
                  style:background={c}
                  onclick={() => (color = c)}
                  aria-label="Цвет {c}"
                ></button>
              {/each}
            </div>
            <input id="track-color" type="color" bind:value={color} class="custom-color-input" />
          </div>
        </div>
      </div>

      <footer class="modal-footer">
        {#if track.channel}
          <button type="button" class="btn danger-btn" onclick={handleClear}>
            Очистить трек
          </button>
        {/if}
        <div class="spacer"></div>
        <button type="button" class="btn" onclick={onclose}>Отмена</button>
        <button type="submit" class="btn primary-btn" disabled={!selectedChannel}>
          Сохранить
        </button>
      </footer>
    </form>
  </div>
</div>

<style>
  .overlay {
    position: fixed; inset: 0; background: rgba(0, 0, 0, 0.7);
    display: flex; align-items: center; justify-content: center;
    z-index: 1000; padding: 16px; backdrop-filter: blur(4px);
  }
  .modal {
    background: var(--panel); border: 1px solid var(--line); border-radius: 16px;
    width: 100%; max-width: 580px; max-height: 90vh;
    display: flex; flex-direction: column; overflow: hidden;
    box-shadow: 0 20px 40px rgba(0, 0, 0, 0.6);
  }
  .modal-header {
    padding: 16px 20px; border-bottom: 1px solid var(--line);
    display: flex; align-items: flex-start; justify-content: space-between;
  }
  .header-title h3 { margin: 0; font-size: 18px; font-weight: 600; }
  .header-title .muted { font-size: 12px; margin-top: 2px; display: block; }
  .close-btn {
    background: transparent; border: none; font-size: 18px; color: var(--fg-muted);
    cursor: pointer; padding: 4px 8px; border-radius: 6px;
  }
  .close-btn:hover { color: var(--fg); background: var(--well); }

  .mode-tabs {
    display: flex; padding: 12px 20px 0; gap: 8px; border-bottom: 1px solid var(--line);
  }
  .tab {
    padding: 8px 14px; font-size: 13px; font-weight: 500; border-radius: 8px 8px 0 0;
    background: transparent; border: 1px solid transparent; border-bottom: none;
    color: var(--fg-muted); cursor: pointer;
  }
  .tab.active {
    background: var(--well); color: var(--fg); border-color: var(--line);
  }

  .modal-form {
    padding: 16px 20px; overflow-y: auto; display: flex; flex-direction: column; gap: 16px;
  }
  .section-label { font-size: 12px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.5px; color: var(--fg-muted); }

  .presets-grid {
    display: grid; grid-template-columns: repeat(auto-fill, minmax(240px, 1fr));
    gap: 8px; max-height: 200px; overflow-y: auto; margin-top: 6px;
    padding-right: 4px;
  }
  .preset-card {
    display: flex; align-items: center; gap: 10px; padding: 8px 12px;
    background: var(--well); border: 1px solid var(--line); border-radius: 10px;
    text-align: left; cursor: pointer; transition: all 0.12s ease;
  }
  .preset-card:hover { border-color: var(--fg-muted); }
  .preset-card.selected { border-color: var(--accent); background: rgba(var(--accent-rgb), 0.08); }
  .preset-icon { font-size: 20px; flex-shrink: 0; }
  .preset-info { flex: 1; min-width: 0; }
  .preset-title { font-size: 13px; font-weight: 600; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .preset-desc { font-size: 11px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; margin-top: 1px; }
  .preset-color-dot { width: 10px; height: 10px; border-radius: 50%; flex-shrink: 0; }

  .details-section {
    display: flex; flex-direction: column; gap: 12px; padding-top: 8px; border-top: 1px solid var(--line);
  }
  .row { display: flex; gap: 12px; }
  .flex-2 { flex: 2; }
  .flex-1 { flex: 1; }
  .field { display: flex; flex-direction: column; gap: 4px; }
  .field label { font-size: 12px; color: var(--fg-muted); font-weight: 500; }
  .field input[type="text"] {
    background: var(--well); border: 1px solid var(--line); border-radius: 8px;
    padding: 8px 10px; font-size: 13px; color: var(--fg);
  }
  .field input[type="text"]:focus {
    outline: none; border-color: var(--accent);
  }

  .color-picker-row {
    display: flex; align-items: center; gap: 10px;
  }
  .palette { display: flex; gap: 6px; flex-wrap: wrap; }
  .palette-btn {
    width: 24px; height: 24px; border-radius: 6px; border: 2px solid transparent;
    cursor: pointer; padding: 0;
  }
  .palette-btn.selected { border-color: #fff; box-shadow: 0 0 6px rgba(255, 255, 255, 0.6); }
  .custom-color-input {
    width: 32px; height: 28px; border: none; background: transparent; cursor: pointer; padding: 0;
  }

  .modal-footer {
    display: flex; align-items: center; gap: 10px; padding-top: 14px;
    border-top: 1px solid var(--line); margin-top: auto;
  }
  .spacer { flex: 1; }
  .btn {
    padding: 8px 16px; font-size: 13px; font-weight: 500; border-radius: 8px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg);
    cursor: pointer;
  }
  .btn:hover { border-color: var(--fg-muted); }
  .primary-btn { background: var(--accent); color: var(--on-accent); border-color: var(--accent); font-weight: 600; }
  .primary-btn:hover { filter: brightness(1.1); }
  .primary-btn:disabled { opacity: 0.5; cursor: not-allowed; }
  .danger-btn { color: var(--danger); }
  .danger-btn:hover { background: rgba(229, 72, 77, 0.15); border-color: var(--danger); }
  .manual { grid-column: 1 / -1; display: flex; gap: 8px; }
  .manual input { flex: 1; }
</style>
