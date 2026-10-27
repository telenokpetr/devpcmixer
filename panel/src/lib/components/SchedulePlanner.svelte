<script lang="ts">
  import { client } from '../client.svelte'
  import type { ScheduleItem } from '../protocol'

  const DAYS = ['Пн', 'Вт', 'Ср', 'Чт', 'Пт', 'Сб', 'Вс']
  const KINDS: Record<string, string> = { alarm: 'Будильник', reminder: 'Напоминание', command: 'Команда' }
  const REPEATS: [string, string][] = [['once', 'Один раз'], ['daily', 'Каждый день'], ['weekdays', 'По будням'], ['weekends', 'По выходным'], ['custom', 'По выбранным дням']]
  const HOURS = Array.from({ length: 24 }, (_, h) => h)

  const tasks = $derived(client.schedule?.tasks ?? [])
  const upcoming = $derived(client.schedule?.upcoming ?? [])

  // Редактор: draft = задача в работе (новая или существующая)
  let draft = $state<ScheduleItem | null>(null)
  let error = $state('')

  const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}` }
  const mask = (dayIndex: number) => 1 << dayIndex                            // Пн = 1 … Вс = 64

  /** Дни недели (0 = понедельник), в которые задача срабатывает на этой неделе. */
  function daysOf(t: ScheduleItem): number[] {
    if (t.repeat === 'daily') return [0, 1, 2, 3, 4, 5, 6]
    if (t.repeat === 'weekdays') return [0, 1, 2, 3, 4]
    if (t.repeat === 'weekends') return [5, 6]
    if (t.repeat === 'custom') return DAYS.map((_, i) => i).filter(i => t.days & mask(i))
    if (t.date) { const d = new Date(t.date + 'T00:00:00'); return [(d.getDay() + 6) % 7] }
    return []
  }

  function chipsAt(day: number, hour: number) {
    return tasks.filter(t => t.enabled && Number(t.time.slice(0, 2)) === hour && daysOf(t).includes(day))
  }

  function fresh(day = (new Date().getDay() + 6) % 7, hour = 8): ScheduleItem {
    const date = new Date(); date.setDate(date.getDate() + ((day - ((date.getDay() + 6) % 7) + 7) % 7))
    const iso = `${date.getFullYear()}-${String(date.getMonth() + 1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`
    return { id: '', title: '', kind: 'reminder', time: `${String(hour).padStart(2, '0')}:00`, date: iso, repeat: 'once', days: 0, command: '', enabled: true }
  }

  function edit(t: ScheduleItem) { draft = { ...t, command: t.command ?? '', date: t.date ?? today() }; error = '' }
  function add(day?: number, hour?: number) { draft = fresh(day, hour); error = '' }

  function save() {
    if (!draft) return
    if (!/^\d{2}:\d{2}$/.test(draft.time)) { error = 'Укажите время'; return }
    if (draft.repeat === 'custom' && !(draft.days & 127)) { error = 'Выберите хотя бы один день недели'; return }
    if (draft.kind === 'command' && !draft.command?.trim()) { error = 'Введите фразу команды, например «режим экранов только основной»'; return }
    const task: Record<string, unknown> = { ...draft }
    if (!task.id) delete task.id
    client.scheduleSet(task)
    draft = null
  }

  function remove() { if (draft?.id) client.scheduleDelete(draft.id); draft = null }
  function toggle(t: ScheduleItem) { client.scheduleSet({ ...t, enabled: !t.enabled }) }
  function toggleDay(i: number) { if (draft) draft.days = draft.days ^ mask(i) }

  const when = (ms: number) => {
    const d = new Date(ms), now = new Date(), tomorrow = new Date(now.getTime() + 86400000)
    const time = d.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })
    return d.toDateString() === now.toDateString() ? `сегодня в ${time}` : d.toDateString() === tomorrow.toDateString() ? `завтра в ${time}` : `${d.toLocaleDateString([], { weekday: 'short', day: 'numeric', month: 'short' })} в ${time}`
  }
  const repeatLabel = (t: ScheduleItem) => t.repeat === 'once' ? (t.date ?? '') : REPEATS.find(r => r[0] === t.repeat)?.[1] ?? ''
</script>

<div class="planner">
  <div class="top">
    <button type="button" class="primary" onclick={() => add()}>+ Добавить задачу</button>
    <span class="hint">Будильник звонит на iPad, напоминание показывается предупреждением, команда выполняется на ПК. Нажмите на клетку сетки, чтобы создать задачу на это время.</span>
  </div>

  {#if draft}
    <form class="settings-card editor" onsubmit={e => { e.preventDefault(); save() }}>
      <h3>{draft.id ? 'Задача' : 'Новая задача'}</h3>
      <div class="row">
        <label>Вид<select bind:value={draft.kind}>{#each Object.entries(KINDS) as [value, label]}<option {value}>{label}</option>{/each}</select></label>
        <label>Время<input type="time" bind:value={draft.time} required /></label>
        <label>Повторять<select bind:value={draft.repeat}>{#each REPEATS as [value, label]}<option {value}>{label}</option>{/each}</select></label>
      </div>
      {#if draft.repeat === 'once'}<label>Дата<input type="date" bind:value={draft.date} required /></label>{/if}
      {#if draft.repeat === 'custom'}
        <div class="days">{#each DAYS as d, i}<button type="button" class:on={!!(draft.days & mask(i))} onclick={() => toggleDay(i)}>{d}</button>{/each}</div>
      {/if}
      <label>{draft.kind === 'command' ? 'Название (необязательно)' : 'Название'}<input bind:value={draft.title} maxlength="80" placeholder={draft.kind === 'alarm' ? 'Будильник' : 'Что напомнить'} /></label>
      {#if draft.kind === 'command'}<label>Команда (как голосом)<input bind:value={draft.command} maxlength="200" placeholder="режим экранов только основной" /></label>{/if}
      <label class="check"><input type="checkbox" bind:checked={draft.enabled} /> Включена</label>
      {#if error}<p class="error" role="status">{error}</p>{/if}
      {#if client.lastError}<p class="error" role="status">{client.lastError}</p>{/if}
      <div class="buttons">
        <button type="submit" class="primary">Сохранить</button>
        <button type="button" onclick={() => (draft = null)}>Отмена</button>
        {#if draft.id}<button type="button" class="danger" onclick={remove}>Удалить</button>{/if}
      </div>
    </form>
  {/if}

  <div class="layout">
    <section class="week" aria-label="Неделя">
      <div class="corner"></div>
      {#each DAYS as d, i}<div class="head" class:today={i === (new Date().getDay() + 6) % 7}>{d}</div>{/each}
      {#each HOURS as h}
        <div class="hour">{String(h).padStart(2, '0')}</div>
        {#each DAYS as _, i}
          <button type="button" class="cell" aria-label={`${DAYS[i]} ${h}:00`} onclick={() => add(i, h)}>
            {#each chipsAt(i, h) as t}
              <span class={`chip ${t.kind}`} role="button" tabindex="0" title={`${t.time} ${t.title}`}
                onclick={e => { e.stopPropagation(); edit(t) }} onkeydown={e => { if (e.key === 'Enter') { e.stopPropagation(); edit(t) } }}>{t.time} {t.title}</span>
            {/each}
          </button>
        {/each}
      {/each}
    </section>

    <aside class="list">
      <h3>Ближайшее</h3>
      {#each upcoming as u}<div class="up"><span class={`dot ${u.kind}`}></span><b>{u.title}</b><small>{when(u.at)}</small></div>
      {:else}<p class="hint">Пока ничего не запланировано.</p>{/each}
      <h3>Все задачи</h3>
      {#each tasks as t}
        <div class="task" class:off={!t.enabled}>
          <button type="button" class="check-btn" aria-label={t.enabled ? 'Выключить' : 'Включить'} onclick={() => toggle(t)}>{t.enabled ? '●' : '○'}</button>
          <button type="button" class="name" onclick={() => edit(t)}><span class={`dot ${t.kind}`}></span>{t.time} · {t.title}<small>{KINDS[t.kind]}, {repeatLabel(t)}</small></button>
        </div>
      {:else}<p class="hint">Задач нет. Добавьте кнопкой выше или голосом: «Фродо, поставь будильник на семь тридцать».</p>{/each}
    </aside>
  </div>
</div>

<style>
  .planner { display: flex; flex-direction: column; gap: 14px; }
  .top { display: flex; gap: 14px; align-items: center; flex-wrap: wrap; }
  .hint { color: var(--fg-muted); font-size: 13px; line-height: 1.5; margin: 0; }
  .editor .row { display: grid; grid-template-columns: repeat(3, minmax(0, 1fr)); gap: 12px; }
  .editor .days { display: flex; gap: 6px; margin: 8px 0; }
  .editor .days button { min-width: 44px; min-height: 40px; }
  .editor .days button.on { background: var(--accent); color: var(--on-accent, #111); }
  .buttons { display: flex; gap: 10px; margin-top: 10px; }
  .layout { display: grid; grid-template-columns: minmax(0, 1fr) 320px; gap: 16px; align-items: start; }
  .week { display: grid; grid-template-columns: 36px repeat(7, minmax(0, 1fr)); border: 1px solid var(--line); border-radius: 10px; overflow: hidden; max-height: 640px; overflow-y: auto; background: var(--panel); }
  .head { position: sticky; top: 0; z-index: 2; background: var(--panel-2); text-align: center; padding: 6px 0; font-weight: 600; border-bottom: 1px solid var(--line); }
  .head.today { color: var(--accent-hi); }
  .corner { position: sticky; top: 0; z-index: 2; background: var(--panel-2); border-bottom: 1px solid var(--line); }
  .hour { color: var(--fg-muted); font-size: 11px; text-align: right; padding: 2px 6px 0 0; border-top: 1px solid var(--line); min-height: 26px; }
  .cell { min-height: 26px; border: 0; border-top: 1px solid var(--line); border-left: 1px solid var(--line); border-radius: 0; background: transparent; padding: 1px; display: flex; flex-direction: column; gap: 1px; align-items: stretch; cursor: pointer; }
  .cell:hover { background: rgba(255, 255, 255, .04); }
  .chip { display: block; font-size: 11px; line-height: 1.3; padding: 1px 4px; border-radius: 4px; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; text-align: left; color: #111; cursor: pointer; }
  .chip.alarm { background: #f2c200; } .chip.reminder { background: #7cb7ff; } .chip.command { background: #c79bff; }
  .list { background: var(--panel); border: 1px solid var(--line); border-radius: 10px; padding: 12px 14px; }
  .list h3 { margin: 6px 0 8px; font-size: 15px; }
  .up { display: grid; grid-template-columns: 14px 1fr; gap: 0 8px; padding: 6px 0; border-top: 1px solid var(--line); }
  .up small { grid-column: 2; color: var(--fg-muted); }
  .dot { display: inline-block; width: 10px; height: 10px; border-radius: 5px; margin-right: 6px; }
  .dot.alarm { background: #f2c200; } .dot.reminder { background: #7cb7ff; } .dot.command { background: #c79bff; }
  .task { display: flex; align-items: stretch; border-top: 1px solid var(--line); }
  .task.off { opacity: .45; }
  .check-btn { border: 0; background: transparent; min-width: 36px; font-size: 16px; }
  .name { flex: 1; text-align: left; border: 0; background: transparent; padding: 8px 4px; display: flex; flex-direction: column; }
  .name small { color: var(--fg-muted); }
  /* Стили карточки повторяют карточки настроек: у вложенного компонента область стилей своя */
  .editor { display: flex; flex-direction: column; gap: 12px; background: var(--panel); border: 1px solid var(--line); border-radius: 10px; padding: 18px 20px; }
  .editor h3 { margin: 0; }
  .editor label { display: flex; flex-direction: column; gap: 6px; font-size: 13px; color: var(--fg-muted); }
  .editor label.check { flex-direction: row; align-items: center; gap: 10px; color: var(--fg); }
  .editor input:not([type='checkbox']), .editor select { width: 100%; box-sizing: border-box; min-height: 40px; padding: 8px 10px; background: var(--well, #111); color: var(--fg); border: 1px solid var(--line); border-radius: 7px; font: inherit; }
  .editor input[type='checkbox'] { width: 20px; height: 20px; accent-color: #f0525c; }
  .editor .error { color: #ff8b94; margin: 0; }
  .editor .primary, .top .primary { background: var(--accent); color: var(--on-accent, #111); border-color: transparent; }
  .editor .danger { color: #ff8b94; }
  @media (max-width: 1000px) { .layout { grid-template-columns: 1fr; } .editor .row { grid-template-columns: 1fr; } }
</style>
