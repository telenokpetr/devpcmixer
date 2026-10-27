<script lang="ts">
  import { ui } from '../ui.svelte'
  let { settings = false }: { settings?: boolean } = $props()
  import { client } from '../client.svelte'
  import { faderRange } from '../faderRange'

  const monitors = $derived(client.monitors)
  const profiles = $derived(client.displayProfiles)
  const activeProfileId = $derived(client.activeDisplayProfileId)
  const currentTopology = $derived(client.currentTopology)
  const presets = $derived(client.imagePresets)
  let newPresetName = $state('')
  function savePreset(e: Event) { e.preventDefault(); const name = newPresetName.trim(); if (name) { client.saveImagePreset(name); newPresetName = '' } }

  // Итог последней команды показываем, пока пользователь его не закроет, но не дольше полуминуты
  let dismissedAt = $state(0)
  const notice = $derived.by(() => {
    const n = client.monitorsNotice
    return n && n.at > dismissedAt && Date.now() - n.at < 30_000 ? n : null
  })

  // Режимы, после которых текущий экран может погаснуть, и смена входа требуют подтверждения
  const RISKY_TOPOLOGIES = ['internal', 'external']

  function chooseTopology(id: string, label: string) {
    if (RISKY_TOPOLOGIES.includes(id) && !confirm(`Режим «${label}»: экран, на котором открыта панель, может погаснуть. Продолжить?`)) return
    client.setDisplayTopology(id)
  }

  function chooseInput(monitorId: string, monitorName: string, e: Event) {
    const select = e.target as HTMLSelectElement
    const previous = client.monitors.find(m => m.id === monitorId)?.activeInput ?? ''
    if (!confirm(`Переключить вход монитора «${monitorName}»? Если на выбранном входе нет сигнала, экран погаснет. Вернуть вход можно кнопками на самом мониторе.`)) {
      select.value = String(previous)
      return
    }
    client.setMonitorInput(monitorId, Number(select.value))
  }

  function applyProfile(id: string) {
    client.applyDisplayProfile(id)
  }

  let newProfileName = $state('')

  const TOPOLOGIES = [
    { id: 'internal', label: 'Только экран ПК', icon: '💻' },
    { id: 'clone', label: 'Повторяющийся', icon: '🪞' },
    { id: 'extend', label: 'Расширить', icon: '🖥️🖥️' },
    { id: 'external', label: 'Только второй экран', icon: '📺' },
  ]

  const PRESETS = [25, 50, 75, 100]

  function handleSaveProfile(e: SubmitEvent) {
    e.preventDefault()
    if (!newProfileName.trim()) return
    client.saveDisplayProfile(newProfileName.trim())
    newProfileName = ''
  }

  // Схема расположения мониторов: прямоугольники в масштабе, номера как в списке (и на экранах по кнопке «Показать номера»)
  let selectedId = $state<string | null>(null)
  const placed = $derived(monitors.filter(m => (m.width ?? 0) > 0).map((m, i) => ({ m, n: i + 1 })))
  const bounds = $derived.by(() => {
    if (placed.length === 0) return { x: 0, y: 0, w: 1, h: 1 }
    const x = Math.min(...placed.map(p => p.m.x ?? 0)), y = Math.min(...placed.map(p => p.m.y ?? 0))
    const r = Math.max(...placed.map(p => (p.m.x ?? 0) + (p.m.width ?? 0))), b = Math.max(...placed.map(p => (p.m.y ?? 0) + (p.m.height ?? 0)))
    return { x, y, w: Math.max(1, r - x), h: Math.max(1, b - y) }
  })
  const selected = $derived(placed.find(p => p.m.id === selectedId) ?? null)
  const pct = (v: number, total: number) => `${(v / total) * 100}%`

  // Расчёт средней или общей яркости для регулятора "Все мониторы"
  const brightMonitors = $derived(monitors.filter(m => m.supportedCapabilities.includes('brightness') && m.brightness !== null))
  const avgBrightness = $derived.by(() => {
    if (brightMonitors.length === 0) return 100
    const sum = brightMonitors.reduce((acc, m) => acc + (m.brightness ?? 100), 0)
    return Math.round(sum / brightMonitors.length)
  })
</script>

<section class="monitors-view">
  {#if notice}
    <div class="notice" class:bad={!notice.ok} role="status">
      <span>{notice.message}</span>
      <button type="button" class="notice-close" aria-label="Закрыть" onclick={() => (dismissedAt = notice.at)}>×</button>
    </div>
  {/if}

  {#if !settings}
  <button type="button" onclick={() => ui.openSettings('monitors')}>Профили и настройки дисплеев →</button>
  <!-- Топология дисплеев Windows -->
  <article class="card topology-card">
    <header>
      <h2>Режим нескольких дисплеев</h2>
      {#if currentTopology}
        <span class="muted badge">Текущий: {TOPOLOGIES.find(t => t.id === currentTopology)?.label ?? currentTopology}</span>
      {/if}
      {#if monitors.some(m => m.dim || m.cursorLocked)}
        <button type="button" class="release" onclick={() => client.monitorRelease()}
          title="Убрать затемнение со всех мониторов и снять замок мыши">Снять затемнение и замок мыши</button>
      {/if}
    </header>
    <div class="topology-grid">
      {#each TOPOLOGIES as t}
        <button
          type="button"
          class="topo-btn"
          class:active={currentTopology === t.id}
          onclick={() => chooseTopology(t.id, t.label)}
        >
          <span class="topo-icon">{t.icon}</span>
          <span class="topo-label">{t.label}</span>
        </button>
      {/each}
    </div>
  </article>

  <!-- Схема расположения: выбрать монитор, показать номера, выровнять яркость -->
  {#if placed.length > 0}
    <article class="card map-card">
      <header>
        <h2>Расположение мониторов</h2>
        <div class="map-actions">
          <button type="button" onclick={() => client.identifyMonitors()} title="Показать крупные номера на самих экранах на пару секунд">Показать номера</button>
          {#if brightMonitors.length > 1}<button type="button" onclick={() => client.matchBrightness()} title="Привести яркость всех мониторов к яркости основного">Выровнять яркость</button>{/if}
        </div>
      </header>
      <div class="map" style={`aspect-ratio: ${bounds.w} / ${bounds.h}`}>
        {#each placed as p (p.m.id)}
          <button type="button" class="mon" class:primary={p.m.isPrimary} class:sel={p.m.id === selectedId}
            style={`left:${pct((p.m.x ?? 0) - bounds.x, bounds.w)};top:${pct((p.m.y ?? 0) - bounds.y, bounds.h)};width:${pct(p.m.width ?? 0, bounds.w)};height:${pct(p.m.height ?? 0, bounds.h)}`}
            onclick={() => (selectedId = selectedId === p.m.id ? null : p.m.id)}>
            <span class="mon-n">{p.n}</span>
            <span class="mon-name">{p.m.name}</span>
            <span class="mon-res">{p.m.width}×{p.m.height}{p.m.isPrimary ? ' · основной' : ''}{p.m.dim ? ' · затемнён' : ''}{p.m.cursorLocked ? ' · мышь заперта' : ''}</span>
          </button>
        {/each}
      </div>
      {#if selected}
        <div class="map-sel">
          <b>Монитор {selected.n}: {selected.m.name}</b>
          <div class="map-actions">
            <button type="button" onclick={() => client.monitorCursor(selected.m.id)}>Курсор сюда</button>
            {#if !selected.m.isPrimary}<button type="button" onclick={() => client.monitorPrimary(selected.m.id)}>Сделать основным</button>{/if}
            <button type="button" onclick={() => client.monitorDim(selected.m.id, selected.m.dim ? 0 : 100)}>{selected.m.dim ? 'Вернуть экран' : 'Чёрный экран'}</button>
            <button type="button" onclick={() => client.monitorLock(selected.m.cursorLocked ? null : selected.m.id)}>{selected.m.cursorLocked ? 'Снять замок мыши' : 'Запереть мышь'}</button>
          </div>
        </div>
      {/if}
    </article>
  {/if}

  <!-- Общий регулятор всех мониторов, если доступно больше одного -->
  {#if brightMonitors.length > 1}
    <article class="card sync-card">
      <header>
        <h2>Все мониторы</h2>
        <span class="num val">{avgBrightness}%</span>
      </header>
      <div class="slider-row">
        <input
          use:faderRange={avgBrightness}
          type="range"
          min="0"
          max="100"
          value={avgBrightness}
          aria-label="Яркость всех мониторов"
          oninput={e => client.setAllBrightness(Number((e.target as HTMLInputElement).value))}
        />
        <div class="presets">
          {#each PRESETS as p}
            <button type="button" class="preset-btn" onclick={() => client.setAllBrightness(p)}>{p}%</button>
          {/each}
        </div>
      </div>
    </article>
  {/if}

  <!-- Список мониторов -->
  <div class="monitors-list">
    {#if monitors.length === 0}
      <p class="empty muted">Мониторы не обнаружены.</p>
    {:else}
      {#each monitors as m (m.id)}
        <article class="card monitor-card">
          <header class="mon-header">
            <div class="mon-title">
              <span class="mon-icon">{m.isInternal ? '💻' : '🖥️'}</span>
              <div>
                <h2>{m.name}</h2>
                <span class="muted proc">{m.id}</span>
              </div>
            </div>
            <div class="tags">
              {#if m.isPrimary}<span class="tag ddc" title="Основной монитор: на нём меню «Пуск» и панель задач">Основной</span>{/if}
              {#if m.cursorLocked}<span class="tag" title="Мышь заперта внутри этого монитора">🔒 Мышь</span>{/if}
              {#if m.dim}<span class="tag" title="Монитор затемнён">{m.dim === 100 ? 'Чёрный' : `Затемнён ${m.dim}%`}</span>{/if}
              {#if m.isInternal}
                <span class="tag">Встроенный (WMI)</span>
              {:else if m.supportedCapabilities.length > 0}
                <span class="tag ddc">DDC/CI</span>
              {:else}
                <span class="tag off">Без DDC/CI</span>
              {/if}
            </div>
          </header>

          <!-- Инструменты экрана: работают на любом мониторе, включая телевизоры без DDC/CI -->
          {#if m.width}
            <div class="tools">
              <div class="tool-buttons">
                <button type="button" onclick={() => client.monitorCursor(m.id)} title="Перенести курсор в центр этого монитора">🖱️ Курсор сюда</button>
                <button type="button" class:on={m.cursorLocked} aria-pressed={m.cursorLocked}
                  onclick={() => client.monitorLock(m.cursorLocked ? null : m.id)}
                  title="Мышь не сможет выйти за границы этого монитора, например в игре">
                  🔒 {m.cursorLocked ? 'Мышь заперта' : 'Запереть мышь'}
                </button>
                <button type="button" disabled={m.isPrimary} onclick={() => client.monitorPrimary(m.id)}
                  title="Сделать основным: на нём меню «Пуск» и панель задач. Расположение мониторов не меняется.">
                  ⭐ {m.isPrimary ? 'Основной' : 'Сделать основным'}
                </button>
                <button type="button" class:on={m.dim === 100} aria-pressed={m.dim === 100}
                  onclick={() => client.monitorDim(m.id, m.dim === 100 ? 0 : 100)}
                  title="Полностью чёрный экран. Мышь и окна продолжают работать.">
                  ⬛ {m.dim === 100 ? 'Включить экран' : 'Чёрный экран'}
                </button>
              </div>
              <div class="control-group">
                <div class="ctl-header">
                  <span class="label">Затемнение</span>
                  <span class="num">{m.dim ?? 0}%</span>
                </div>
                <input use:faderRange={m.dim ?? 0} type="range" min="0" max="100" step="5" value={m.dim ?? 0}
                  aria-label="Затемнение {m.name}"
                  oninput={e => client.monitorDim(m.id, Number((e.target as HTMLInputElement).value))} />
              </div>
            </div>
          {/if}

          <!-- Яркость -->
          {#if m.supportedCapabilities.includes('brightness') && m.brightness !== null}
            <div class="control-group">
              <div class="ctl-header">
                <span class="label">Яркость</span>
                <span class="num val">{m.brightness}%</span>
              </div>
              <div class="slider-row">
                <input
                  use:faderRange={m.brightness}
                  type="range"
                  min="0"
                  max="100"
                  value={m.brightness}
                  aria-label="Яркость {m.name}"
                  oninput={e => client.setBrightness(m.id, Number((e.target as HTMLInputElement).value))}
                />
                <div class="presets">
                  {#each PRESETS as p}
                    <button type="button" class="preset-btn" onclick={() => client.setBrightness(m.id, p)}>{p}%</button>
                  {/each}
                </div>
              </div>
            </div>
          {/if}

          <!-- Контраст -->
          {#if m.supportedCapabilities.includes('contrast') && m.contrast !== null}
            <div class="control-group">
              <div class="ctl-header">
                <span class="label">Контраст</span>
                <span class="num val">{m.contrast}%</span>
              </div>
              <div class="slider-row">
                <input
                  use:faderRange={m.contrast}
                  type="range"
                  min="0"
                  max="100"
                  value={m.contrast}
                  aria-label="Контраст {m.name}"
                  oninput={e => client.setContrast(m.id, Number((e.target as HTMLInputElement).value))}
                />
                <div class="presets">
                  {#each PRESETS as p}
                    <button type="button" class="preset-btn" onclick={() => client.setContrast(m.id, p)}>{p}%</button>
                  {/each}
                </div>
              </div>
            </div>
          {/if}

          <!-- Видеовход -->
          {#if m.supportedCapabilities.includes('input') && m.inputs.length > 0}
            <div class="control-group">
              <div class="ctl-header">
                <span class="label">Видеовход (VCP 0x60)</span>
              </div>
              <div class="inputs-row">
                <select
                  value={m.activeInput ?? ''}
                  aria-label="Вход для {m.name}"
                  onchange={e => chooseInput(m.id, m.name, e)}
                >
                  <option value="" disabled>Выберите видеовход…</option>
                  {#each m.inputs as inp}
                    <option value={inp.code}>{inp.name}</option>
                  {/each}
                </select>
              </div>
            </div>
          {/if}

          {#if m.supportedCapabilities.length === 0}
            <p class="notice muted">
              Управление яркостью по кабелю (DDC/CI) недоступно. Включите DDC/CI в экранном меню монитора (OSD), если оно отключено.
            </p>
          {/if}
        </article>
      {/each}
    {/if}
  </div>

  {:else}
  <!-- Пресеты изображения -->
  <article class="card profiles-card">
    <header>
      <h2>Пресеты изображения</h2>
      <span class="muted">Яркость, контраст и вход всех мониторов («День», «Ночь», «Кино»). Голосом: «режим ночь»</span>
    </header>
    <label class="link-row"><input type="checkbox" checked={client.linkBrightness} onchange={e => client.setLinkBrightness(e.currentTarget.checked)} /> Связать яркость: ползунок любого монитора меняет все</label>
    <form class="save-form" onsubmit={savePreset}>
      <input type="text" placeholder="Название пресета (напр. «Ночь»)" bind:value={newPresetName} />
      <button type="submit" class="save-btn" disabled={!newPresetName.trim()}>Сохранить текущие</button>
    </form>
    {#if presets.length > 0}
      <ul class="profile-list">
        {#each presets as p (p.id)}
          <li>
            <div class="prof-info"><span class="prof-name">{p.name}</span></div>
            <div class="prof-actions">
              <button type="button" class="apply-btn" onclick={() => client.applyImagePreset(p.id)}>Применить</button>
              <button type="button" class="del-btn" title="Удалить пресет" onclick={() => client.deleteImagePreset(p.id)}>✕</button>
            </div>
          </li>
        {/each}
      </ul>
    {/if}
  </article>

  <!-- Профили дисплеев -->
  <article class="card profiles-card">
    <header>
      <h2>Профили дисплеев</h2>
      <span class="muted">Сохранение текущего расположения, разрешений и режимов</span>
    </header>

    <form class="save-form" onsubmit={handleSaveProfile}>
      <input
        type="text"
        placeholder="Название профиля (напр. «Игры», «Работа»)"
        bind:value={newProfileName}
      />
      <button type="submit" class="save-btn" disabled={!newProfileName.trim()}>Сохранить текущий</button>
    </form>

    {#if profiles.length > 0}
      <ul class="profile-list">
        {#each profiles as p (p.id)}
          <li class:active={p.id === activeProfileId}>
            <div class="prof-info">
              <span class="prof-name">{p.name}</span>
              {#if p.topology}
                <span class="muted prof-topo">Режим: {p.topology}</span>
              {/if}
            </div>
            <div class="prof-actions">
              <button
                type="button"
                class="apply-btn"
                class:active={p.id === activeProfileId}
                onclick={() => applyProfile(p.id)}
              >
                {p.id === activeProfileId ? 'Активен' : 'Применить'}
              </button>
              <button
                type="button"
                class="del-btn"
                title="Удалить профиль"
                onclick={() => client.deleteDisplayProfile(p.id)}
              >
                ✕
              </button>
            </div>
          </li>
        {/each}
      </ul>
    {/if}
  </article>
  {/if}
</section>

<style>
  .notice {
    display: flex; align-items: flex-start; justify-content: space-between; gap: 12px;
    padding: 10px 14px; border-radius: 10px; font-size: 14px; line-height: 1.35;
    background: rgba(70, 194, 138, 0.12); border: 1px solid rgba(70, 194, 138, 0.4);
  }
  .notice.bad { background: rgba(var(--accent-rgb), 0.1); border-color: rgba(var(--accent-rgb), 0.4); }
  .notice-close { border: 0; background: transparent; font-size: 20px; line-height: 1; padding: 0 4px; cursor: pointer; }
  .monitors-view {
    padding: 12px 16px 24px;
    display: flex;
    flex-direction: column;
    gap: 16px;
    max-width: 760px;
    width: 100%;
    margin: 0 auto;
  }
  .card {
    background: var(--panel);
    border: 1px solid var(--line);
    border-radius: 12px;
    padding: 16px;
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
  header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  header h2 {
    margin: 0;
    font-size: 16px;
    font-weight: 600;
  }
  .badge {
    font-size: 13px;
    background: var(--well);
    padding: 3px 8px;
    border-radius: 6px;
  }
  .topology-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(130px, 1fr));
    gap: 8px;
  }
  .topo-btn {
    border: 1px solid var(--line);
    background: var(--well);
    padding: 12px 8px;
    border-radius: 10px;
    display: flex;
    flex-direction: column;
    align-items: center;
    gap: 6px;
    font-size: 13px;
    cursor: pointer;
    transition: all 0.15s ease;
  }
  .topo-btn:hover {
    border-color: var(--accent);
  }
  .topo-btn.active {
    background: var(--accent);
    color: var(--on-accent);
    font-weight: 600;
    border-color: var(--accent);
  }
  .topo-icon {
    font-size: 20px;
  }
  .monitors-list {
    display: flex;
    flex-direction: column;
    gap: 12px;
  }
  .mon-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }
  .mon-title {
    display: flex;
    align-items: center;
    gap: 10px;
  }
  .mon-icon {
    font-size: 24px;
  }
  .proc {
    font-size: 12px;
  }
  .tags {
    display: flex;
    gap: 6px;
  }
  .tag {
    font-size: 11px;
    padding: 2px 7px;
    border-radius: 4px;
    background: var(--well);
    border: 1px solid var(--line);
  }
  .tag.ddc {
    background: rgba(80, 200, 120, 0.15);
    color: #4ade80;
    border-color: rgba(80, 200, 120, 0.3);
  }
  .tag.off {
    opacity: 0.7;
  }
  .control-group {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .ctl-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
    font-size: 13px;
  }
  .slider-row {
    display: flex;
    align-items: center;
    gap: 12px;
  }
  input[type="range"] {
    flex: 1;
    height: 8px;
    border-radius: 4px;
    background: var(--well);
    outline: none;
    cursor: pointer;
  }
  .presets {
    display: flex;
    gap: 4px;
  }
  .preset-btn {
    border: 1px solid var(--line);
    background: var(--well);
    padding: 3px 8px;
    border-radius: 6px;
    font-size: 11px;
    cursor: pointer;
  }
  .preset-btn:hover {
    border-color: var(--accent);
  }
  .val {
    font-weight: 600;
  }
  .num {
    font-variant-numeric: tabular-nums;
  }
  .inputs-row select {
    width: 100%;
    padding: 8px 12px;
    background: var(--well);
    border: 1px solid var(--line);
    border-radius: 8px;
    color: inherit;
    font-size: 14px;
  }
  .notice {
    font-size: 13px;
    margin: 4px 0 0;
  }
  .save-form {
    display: flex;
    gap: 8px;
  }
  .save-form input {
    flex: 1;
    padding: 8px 12px;
    background: var(--well);
    border: 1px solid var(--line);
    border-radius: 8px;
    color: inherit;
    font-size: 14px;
  }
  .save-btn {
    padding: 8px 16px;
    background: var(--well);
    border: 1px solid var(--line);
    border-radius: 8px;
    font-size: 13px;
    cursor: pointer;
    font-weight: 500;
  }
  .save-btn:not(:disabled):hover {
    border-color: var(--accent);
  }
  .map-card header { display: flex; align-items: center; justify-content: space-between; gap: 12px; flex-wrap: wrap; }
  .map-actions { display: flex; gap: 8px; flex-wrap: wrap; }
  .map { position: relative; width: 100%; max-height: 260px; margin: 10px auto 0; background: var(--well, #111); border: 1px solid var(--line); border-radius: 10px; }
  .mon { position: absolute; box-sizing: border-box; display: flex; flex-direction: column; align-items: center; justify-content: center; gap: 2px; padding: 4px; overflow: hidden; text-align: center; border: 2px solid var(--line); border-radius: 6px; background: var(--panel-2, #222); color: var(--fg); cursor: pointer; min-height: 0; }
  .mon.primary { border-color: var(--accent); }
  .mon.sel { background: rgba(var(--accent-rgb, 244, 191, 69), .25); }
  .mon-n { font-size: 26px; font-weight: 700; color: var(--accent-hi); line-height: 1; }
  .mon-name { font-size: 12px; max-width: 100%; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }
  .mon-res { font-size: 11px; color: var(--fg-muted); }
  .map-sel { display: flex; justify-content: space-between; align-items: center; gap: 12px; flex-wrap: wrap; margin-top: 12px; }
  .link-row { display: flex; align-items: center; gap: 10px; margin: 6px 0 10px; color: var(--fg); }
  .link-row input { width: 20px; height: 20px; accent-color: #f0525c; }
  .profile-list {
    list-style: none;
    margin: 0;
    padding: 0;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .profile-list li {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    background: var(--well);
    border: 1px solid var(--line);
    border-radius: 8px;
    padding: 8px 12px;
  }
  .prof-info {
    display: flex;
    flex-direction: column;
    min-width: 0;
  }
  .prof-name {
    font-weight: 500;
    font-size: 14px;
  }
  .prof-topo {
    font-size: 12px;
  }
  .prof-actions {
    display: flex;
    align-items: center;
    gap: 6px;
  }
  .apply-btn {
    border: 1px solid var(--line);
    background: var(--panel);
    padding: 5px 12px;
    border-radius: 6px;
    font-size: 13px;
    cursor: pointer;
  }
  .apply-btn.active {
    background: var(--accent);
    color: var(--on-accent);
    font-weight: 600;
    border-color: var(--accent);
  }
  .del-btn {
    border: none;
    background: transparent;
    color: var(--muted);
    padding: 5px 8px;
    cursor: pointer;
    font-size: 14px;
    border-radius: 4px;
  }
  .del-btn:hover {
    color: var(--danger);
  }
  .tools { display: flex; flex-direction: column; gap: 10px; margin: 6px 0 10px; }
  .tool-buttons { display: flex; flex-wrap: wrap; gap: 8px; }
  .tool-buttons button, .release {
    min-height: 40px; padding: 0 14px; border-radius: 10px; border: 1px solid var(--line);
    background: var(--well); color: var(--fg); cursor: pointer; font-size: 14px;
  }
  .tool-buttons button.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
  .tool-buttons button:disabled { opacity: 0.5; cursor: default; }
  .release { border-color: var(--accent); }
</style>
