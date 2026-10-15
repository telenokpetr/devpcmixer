<script lang="ts">
  import { client } from '../client.svelte'

  const monitors = $derived(client.monitors)
  const profiles = $derived(client.displayProfiles)
  const activeProfileId = $derived(client.activeDisplayProfileId)
  const currentTopology = $derived(client.currentTopology)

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

  <!-- Топология дисплеев Windows -->
  <article class="card topology-card">
    <header>
      <h2>Режим нескольких дисплеев</h2>
      {#if currentTopology}
        <span class="muted badge">Текущий: {TOPOLOGIES.find(t => t.id === currentTopology)?.label ?? currentTopology}</span>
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

  <!-- Общий регулятор всех мониторов, если доступно больше одного -->
  {#if brightMonitors.length > 1}
    <article class="card sync-card">
      <header>
        <h2>Все мониторы</h2>
        <span class="num val">{avgBrightness}%</span>
      </header>
      <div class="slider-row">
        <input
          type="range"
          min="0"
          max="100"
          value={avgBrightness}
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
              {#if m.isInternal}
                <span class="tag">Встроенный (WMI)</span>
              {:else if m.supportedCapabilities.length > 0}
                <span class="tag ddc">DDC/CI</span>
              {:else}
                <span class="tag off">Без DDC/CI</span>
              {/if}
            </div>
          </header>

          <!-- Яркость -->
          {#if m.supportedCapabilities.includes('brightness') && m.brightness !== null}
            <div class="control-group">
              <div class="ctl-header">
                <span class="label">Яркость</span>
                <span class="num val">{m.brightness}%</span>
              </div>
              <div class="slider-row">
                <input
                  type="range"
                  min="0"
                  max="100"
                  value={m.brightness}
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
                  type="range"
                  min="0"
                  max="100"
                  value={m.contrast}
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
</section>

<style>
  .notice {
    display: flex; align-items: flex-start; justify-content: space-between; gap: 12px;
    padding: 10px 14px; border-radius: 10px; font-size: 14px; line-height: 1.35;
    background: rgba(70, 194, 138, 0.12); border: 1px solid rgba(70, 194, 138, 0.4);
  }
  .notice.bad { background: rgba(255, 200, 61, 0.1); border-color: rgba(255, 200, 61, 0.4); }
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
    color: #000;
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
    color: #000;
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
</style>
