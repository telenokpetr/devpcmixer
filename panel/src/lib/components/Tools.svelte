<script lang="ts">
  import { ui } from '../ui.svelte'
  let { settings = false }: { settings?: boolean } = $props()
  import { client } from '../client.svelte'
  import type { ActionDescriptor, HotkeyDraft } from '../protocol'

  const tools = $derived(client.tools)

  // ------------------------------------------------------------ скрипты
  let newPath = $state('')
  let newName = $state('')

  function addScript(e: Event) {
    e.preventDefault()
    if (!newPath.trim()) return
    client.toolsScript('add', { path: newPath.trim(), name: newName.trim() || undefined })
    newPath = ''
    newName = ''
  }

  // ------------------------------------------------------------ автокликер
  let interval = $state(100)
  let button = $state('left')
  let clickerSynced = false
  $effect(() => {
    if (tools && !clickerSynced) { interval = tools.autoClicker.intervalMs; button = tools.autoClicker.button; clickerSynced = true }
  })
  const saveClicker = () => client.toolsClicker({ intervalMs: Math.max(10, Number(interval) || 100), button })

  // ------------------------------------------------------------ горячие клавиши
  let draft = $state<HotkeyDraft[]>([])
  let dirty = $state(false)
  $effect(() => {
    if (tools && !dirty) draft = tools.hotkeys.map(h => ({ id: h.id, keys: h.keys, actionType: h.actionType, params: { ...h.params } }))
  })

  const actionsByCategory = $derived.by(() => {
    const map = new Map<string, ActionDescriptor[]>()
    for (const d of client.actionDescriptors) {
      if (d.type.startsWith('metric.')) continue // показатели нужны для кнопок, а не для клавиш
      if (!map.has(d.category)) map.set(d.category, [])
      map.get(d.category)!.push(d)
    }
    return [...map.entries()]
  })
  const descriptor = (type: string) => client.actionDescriptors.find(d => d.type === type)

  function addHotkey() {
    draft = [...draft, { id: '', keys: '', actionType: '', params: {} }]
    dirty = true
  }
  function removeHotkey(i: number) {
    draft = draft.filter((_, k) => k !== i)
    dirty = true
  }
  function setAction(i: number, type: string) {
    const d = descriptor(type)
    const params: Record<string, string> = {}
    for (const p of d?.parameters ?? []) if (p.defaultValue) params[p.name] = p.defaultValue
    draft[i] = { ...draft[i], actionType: type, params }
    dirty = true
  }
  function saveHotkeys() {
    client.toolsHotkeys(draft)
    dirty = false
  }

  const KEY_NAMES: Record<string, string> = {
    ArrowUp: 'Up', ArrowDown: 'Down', ArrowLeft: 'Left', ArrowRight: 'Right', Escape: 'Esc', ' ': 'Space', Enter: 'Enter',
    Tab: 'Tab', Backspace: 'Backspace', Delete: 'Delete', Insert: 'Insert', Home: 'Home', End: 'End', PageUp: 'PageUp', PageDown: 'PageDown',
    PrintScreen: 'PrintScreen', AudioVolumeMute: 'volume_mute', AudioVolumeDown: 'volume_down', AudioVolumeUp: 'volume_up',
    MediaPlayPause: 'media_play_pause', MediaTrackNext: 'media_next', MediaTrackPrevious: 'media_prev',
  }

  /** Фиксирует нажатое сочетание в поле: Ctrl+Alt+M, F6, Win+Up. Модификаторы без основной клавиши игнорируются. */
  function capture(i: number, e: KeyboardEvent) {
    if (e.key === 'Tab') return // Tab оставляем для перехода между полями
    e.preventDefault()
    if (['Control', 'Alt', 'Shift', 'Meta'].includes(e.key)) return
    let key = KEY_NAMES[e.key] ?? (/^F\d{1,2}$/.test(e.key) ? e.key : e.key.length === 1 ? e.key.toUpperCase() : '')
    if (!key) return
    const mods = [e.ctrlKey && 'Ctrl', e.altKey && 'Alt', e.shiftKey && 'Shift', e.metaKey && 'Win'].filter(Boolean)
    draft[i] = { ...draft[i], keys: [...mods, key].join('+') }
    dirty = true
  }

  const statusOf = (h: HotkeyDraft) => tools?.hotkeys.find(s => s.id === h.id)
</script>

<section class="tools">
  {#if tools?.notice}
    <div class="notice" role="status">{tools.notice}</div>
  {/if}

  {#if !settings}<button type="button" onclick={() => ui.openSettings('keys')}>Настройки клавиш, скриптов и автокликера →</button>{/if}
  <!-- ===================== Мини-микшер ===================== -->
  <article class="card">
    <header>
      <h2>Мини-микшер на рабочем столе ПК</h2>
      <span class="muted">Маленькое окно поверх остальных: основной звук, микрофон и приложения. Перетаскивается мышью, положение запоминается.</span>
    </header>
    <div class="actions">
      <button type="button" class="primary" onclick={() => client.runActionDirect('widget.show')}>Показать на ПК</button>
      <button type="button" onclick={() => client.runActionDirect('widget.hide')}>Скрыть</button>
    </div>
    <p class="muted hint">Тот же виджет можно включить из меню значка в трее или назначить на кнопку пульта и горячую клавишу («Мини-микшер на ПК»). Виджет для рабочего стола Android ставится из приложения DeckPanel для Android.</p>
  </article>

  <!-- ===================== Скрипты ===================== -->
  <article class="card">
    <header>
      <h2>Скрипты</h2>
      <span class="muted">AutoHotkey, PowerShell, bat. Запуск и остановка из панели и кнопками пульта.</span>
    </header>

    {#if tools && !tools.scriptEngineAvailable}
      <p class="muted">Запуск скриптов недоступен на этом компьютере.</p>
    {/if}

    {#if settings && tools?.detected.length}
      <div class="detected">
        <strong>Найдены запущенные скрипты AutoHotkey</strong>
        {#each tools.detected as d (d.pid)}
          <div class="row">
            <span class="grow"><span class="name">{d.name}</span> <span class="muted path">{d.path}</span></span>
            <button type="button" onclick={() => client.toolsScript('add', { path: d.path, name: d.name })}>Добавить в DeckPanel</button>
          </div>
        {/each}
      </div>
    {/if}

    {#each tools?.scripts ?? [] as s (s.id)}
      <div class="script" class:missing={s.missing}>
        <div class="row">
          <span class="dot" class:on={s.running} title={s.running ? 'Работает' : 'Остановлен'}></span>
          <span class="grow">
            <span class="name">{s.name}</span> <span class="tag">{s.kind}</span>
            <span class="muted path" title={s.path}>{s.path}</span>
            {#if s.missing}<span class="warn">файл не найден</span>{/if}
          </span>
        </div>
        <div class="actions">
          <button type="button" class:primary={!s.running} onclick={() => client.toolsScript(s.running ? 'stop' : 'start', { id: s.id })} disabled={s.missing}>
            {s.running ? '⏹ Остановить' : '▶ Запустить'}
          </button>
          <button type="button" onclick={() => client.toolsScript('restart', { id: s.id })} disabled={s.missing}>🔁 Перезапустить</button>
          {#if settings}<label class="check"><input type="checkbox" checked={s.autoStart} onchange={e => client.toolsScript('autostart', { id: s.id, value: (e.target as HTMLInputElement).checked })} /> Запускать вместе с агентом</label>{/if}
          {#if settings}<button type="button" class="danger" onclick={() => client.toolsScript('remove', { id: s.id })} title="Убрать из списка (запущенный скрипт продолжит работать)">Убрать</button>{/if}
        </div>
      </div>
    {:else}
      <p class="muted">Скриптов пока нет. Добавьте файл по полному пути на ПК или выберите из найденных.</p>
    {/each}

    {#if settings}<form class="add" onsubmit={addScript}>
      <input bind:value={newPath} placeholder="Путь к скрипту на ПК, например C:\Scripts\hotkeys.ahk" spellcheck="false" autocapitalize="off" />
      <input bind:value={newName} placeholder="Название (необязательно)" />
      <button type="submit" class="primary" disabled={!newPath.trim()}>Добавить</button>
    </form>{/if}
  </article>

  <!-- ===================== Автокликер ===================== -->
  <article class="card">
    <header>
      <h2>Автокликер</h2>
      <span class="muted">Щёлкает кнопкой мыши в том месте, где стоит курсор. Включается кнопкой, клавишей или кнопкой пульта.</span>
    </header>
    {#if tools}
      <div class="clicker">
        {#if settings}<label>Интервал, мс
          <input type="number" min="10" max="60000" step="10" bind:value={interval} onchange={saveClicker} />
        </label>
        <label>Кнопка мыши
          <select bind:value={button} onchange={saveClicker}>
            <option value="left">Левая</option>
            <option value="right">Правая</option>
            <option value="middle">Средняя</option>
          </select>
        </label>
        {:else}<span class="muted">{interval} мс · {button}</span>{/if}
        <button type="button" class:primary={!tools.autoClicker.running} class:danger={tools.autoClicker.running}
          onclick={() => client.toolsClicker({ op: tools.autoClicker.running ? 'stop' : 'start' })}>
          {tools.autoClicker.running ? '🛑 Выключить' : '▶ Включить'}
        </button>
        <span class="muted">Щелчков: {tools.autoClicker.clicks}</span>
      </div>
      <p class="muted hint">Автокликер работает, пока вы его не выключите, но не дольше 30 минут (или пока работает агент). Выберите клавишу ниже, например F6, чтобы выключать его не глядя.</p>
    {/if}
  </article>

  {#if settings}
  <!-- ===================== Горячие клавиши ===================== -->
  <article class="card">
    <header>
      <h2>Горячие клавиши</h2>
      <span class="muted">Сочетания, которые работают в любой программе и запускают любое действие DeckPanel.</span>
    </header>

    {#each draft as h, i (i)}
      {@const status = statusOf(h)}
      {@const d = descriptor(h.actionType)}
      <div class="hotkey">
        <input class="keys" readonly value={h.keys} placeholder="Нажмите сочетание…" onkeydown={e => capture(i, e)} aria-label="Сочетание клавиш" />
        <select value={h.actionType} onchange={e => setAction(i, (e.target as HTMLSelectElement).value)} aria-label="Действие">
          <option value="">Выберите действие…</option>
          {#each actionsByCategory as [category, list]}
            <optgroup label={category}>
              {#each list as a}<option value={a.type}>{a.name}</option>{/each}
            </optgroup>
          {/each}
        </select>
        {#each d?.parameters ?? [] as p (p.name)}
          {#if p.options?.length}
            <select value={h.params[p.name] ?? ''} onchange={e => { draft[i].params[p.name] = (e.target as HTMLSelectElement).value; dirty = true }} aria-label={p.label}>
              {#each p.options as o}<option value={o}>{o}</option>{/each}
            </select>
          {:else}
            <input value={h.params[p.name] ?? ''} placeholder={p.label} oninput={e => { draft[i].params[p.name] = (e.target as HTMLInputElement).value; dirty = true }} aria-label={p.label} />
          {/if}
        {/each}
        <button type="button" class="danger" onclick={() => removeHotkey(i)} aria-label="Удалить сочетание">✕</button>
        {#if status && !dirty}
          <span class="status" class:bad={!status.registered}>{status.registered ? '✓ работает' : status.error}</span>
        {/if}
      </div>
    {:else}
      <p class="muted">Сочетаний пока нет.</p>
    {/each}

    <div class="actions">
      <button type="button" onclick={addHotkey}>+ Добавить сочетание</button>
      <button type="button" class="primary" onclick={saveHotkeys} disabled={!dirty}>Сохранить</button>
    </div>
    <p class="muted hint">Нажмите в поле сочетания нужную комбинацию. Обычные клавиши без Ctrl, Alt, Shift или Win не принимаются: они перестали бы печататься. Клавиши F1–F24 можно использовать отдельно.</p>
  </article>
  {/if}
</section>

<style>
  .tools { padding: 12px 16px 32px; display: flex; flex-direction: column; gap: 14px; max-width: 920px; width: 100%; margin: 0 auto; }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: 14px; padding: 14px 16px; display: flex; flex-direction: column; gap: 10px; }
  header { display: flex; flex-direction: column; gap: 2px; }
  h2 { margin: 0; font-size: 17px; }
  .notice { background: rgba(var(--accent-rgb), 0.1); border: 1px solid rgba(var(--accent-rgb), 0.4); border-radius: 10px; padding: 8px 12px; font-size: 14px; }
  .detected { background: var(--well); border-radius: 10px; padding: 10px; display: flex; flex-direction: column; gap: 6px; }
  .row { display: flex; align-items: center; gap: 10px; min-width: 0; }
  .grow { flex: 1; min-width: 0; display: flex; flex-wrap: wrap; gap: 6px; align-items: baseline; }
  .name { font-weight: 600; }
  .path { font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; max-width: 100%; }
  .tag { font-size: 11px; padding: 1px 6px; border-radius: 6px; background: var(--well); color: var(--fg-muted); }
  .warn { color: var(--danger); font-size: 12px; }
  .script { border: 1px solid var(--line); border-radius: 10px; padding: 10px; display: flex; flex-direction: column; gap: 8px; }
  .script.missing { opacity: 0.7; }
  .dot { width: 10px; height: 10px; border-radius: 50%; background: var(--line); flex-shrink: 0; }
  .dot.on { background: var(--ok); }
  .actions, .clicker, .add, .hotkey { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
  .clicker label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--fg-muted); }
  .clicker input[type='number'] { width: 110px; }
  .add input { flex: 1 1 220px; }
  .check { display: inline-flex; align-items: center; gap: 6px; font-size: 13px; }
  .hotkey { border: 1px solid var(--line); border-radius: 10px; padding: 8px; }
  .hotkey .keys { width: 170px; text-align: center; font-weight: 600; cursor: pointer; }
  .hotkey select { min-width: 160px; flex: 1 1 200px; }
  .status { font-size: 12px; color: var(--ok); flex-basis: 100%; }
  .status.bad { color: var(--danger); }
  .hint { font-size: 13px; margin: 0; }
  button { min-height: 38px; padding: 0 12px; border-radius: 10px; border: 1px solid var(--line); background: var(--well); color: var(--fg); cursor: pointer; font-size: 14px; }
  button.primary { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
  button.danger { color: var(--danger); }
  button:disabled { opacity: 0.5; cursor: default; }
  input, select { min-height: 38px; border-radius: 10px; border: 1px solid var(--line); background: var(--well); color: var(--fg); padding: 0 10px; font-size: 14px; }
</style>
