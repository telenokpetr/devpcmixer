<script lang="ts">
  import { tick } from 'svelte'
  import { client } from '../client.svelte'
  import type { ActionDescriptor, ActionSlot } from '../protocol'
  import { LAUNCH_PRESETS, LAUNCH_GROUPS, type LaunchPreset } from '../launch-presets'

  let {
    slot,
    pageId,
    onclose,
  }: {
    slot: ActionSlot
    pageId: string
    onclose: () => void
  } = $props()

  const descriptors = $derived(client.actionDescriptors)
  const obs = $derived(client.obs)

  // svelte-ignore state_referenced_locally
  let selectedType = $state(slot.actionType ?? '')
  // svelte-ignore state_referenced_locally
  let name = $state(slot.name ?? '')
  // svelte-ignore state_referenced_locally
  let icon = $state(slot.icon ?? '')
  // svelte-ignore state_referenced_locally
  let params = $state<Record<string, string>>({ ...(slot.params ?? {}) })
  let categoryFilter = $state<string>('all')

  const currentDescriptor = $derived(descriptors.find(d => d.type === selectedType))

  const categories = $derived.by(() => {
    const set = new Set<string>()
    for (const d of descriptors) {
      if (d.category) set.add(d.category)
    }
    return Array.from(set)
  })

  const filteredDescriptors = $derived(
    categoryFilter === 'all'
      ? descriptors
      : descriptors.filter(d => d.category === categoryFilter)
  )

  function selectAction(d: ActionDescriptor) {
    selectedType = d.type
    name = d.name
    icon = d.defaultIcon

    const newParams: Record<string, string> = {}
    for (const p of d.parameters) {
      newParams[p.name] = p.defaultValue ?? ''
    }
    params = newParams
    void tick().then(() => document.getElementById(`action-config-${slot.index}`)?.scrollIntoView({ block: 'nearest' }))
  }

  const launchDescriptor = $derived(descriptors.find(d => d.type === 'launch'))

  function selectPreset(p: LaunchPreset) {
    selectedType = 'launch'
    name = p.name
    icon = p.icon
    params = { target: p.target }
    void tick().then(() => document.getElementById(`action-config-${slot.index}`)?.scrollIntoView({ block: 'nearest' }))
  }

  function handleSave(e: SubmitEvent) {
    e.preventDefault()
    if (!selectedType) return
    client.setActionSlot(
      pageId,
      slot.index,
      selectedType,
      name.trim() || (currentDescriptor?.name ?? 'Действие'),
      icon.trim() || (currentDescriptor?.defaultIcon ?? '⚡'),
      params
    )
    onclose()
  }

  function handleClear() {
    client.setActionSlot(pageId, slot.index, null, '', '', {})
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
      <h3>Настройка кнопки {slot.index + 1}</h3>
      <button type="button" class="close-btn" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>

    <div class="modal-body">
    <div class="category-tabs" role="tablist">
      <button
        type="button"
        class="tab"
        class:active={categoryFilter === 'all'}
        onclick={() => (categoryFilter = 'all')}
      >
        Все
      </button>
      {#each categories as cat}
        <button
          type="button"
          class="tab"
          class:active={categoryFilter === cat}
          onclick={() => (categoryFilter = cat)}
        >
          {cat}
        </button>
      {/each}
    </div>

    <div class="descriptors-grid">
      {#each filteredDescriptors as d}
        <button
          type="button"
          class="desc-card"
          class:selected={selectedType === d.type}
          onclick={() => selectAction(d)}
        >
          <span class="desc-icon">{d.defaultIcon}</span>
          <div class="desc-info">
            <span class="desc-name">{d.name}</span>
            <span class="desc-cat muted">{d.category}</span>
          </div>
        </button>
      {/each}
    </div>

    {#if launchDescriptor && (categoryFilter === 'all' || categoryFilter === launchDescriptor.category)}
      {#each LAUNCH_GROUPS as g}
        <span class="section-title">{g === 'Игры' ? 'Популярные игры' : g === 'Программы' ? 'Популярные программы' : g}</span>
        <div class="descriptors-grid">
          {#each LAUNCH_PRESETS.filter(p => p.group === g) as p}
            <button type="button" class="desc-card" class:selected={selectedType === 'launch' && params.target === p.target} onclick={() => selectPreset(p)}>
              <span class="desc-icon">{p.icon}</span>
              <div class="desc-info">
                <span class="desc-name">{p.name}</span>
                <span class="desc-cat muted">Запуск</span>
              </div>
            </button>
          {/each}
        </div>
      {/each}
    {/if}

    {#if currentDescriptor}
      <form id="action-config-{slot.index}" class="config-form" onsubmit={handleSave}>
        <div class="form-row dual">
          <label>
            <span class="label-text">Название кнопки</span>
            <input type="text" bind:value={name} placeholder={currentDescriptor.name} required />
          </label>
          <label class="icon-label">
            <span class="label-text">Иконка</span>
            <input type="text" bind:value={icon} placeholder={currentDescriptor.defaultIcon} maxlength="4" />
          </label>
        </div>

        {#if currentDescriptor.parameters.length > 0}
          <div class="params-section">
            <span class="section-title">Параметры действия</span>
            {#each currentDescriptor.parameters as p}
              <label class="param-row">
                <span class="label-text">{p.label}</span>
                {#if p.name === 'scene' && obs?.scenes && obs.scenes.length > 0}
                  <select bind:value={params[p.name]}>
                    <option value="">Выберите сцену OBS...</option>
                    {#each obs.scenes as sc}
                      <option value={sc}>{sc}</option>
                    {/each}
                  </select>
                {:else if p.options && p.options.length > 0}
                  <select bind:value={params[p.name]}>
                    {#each p.options as opt}
                      <option value={opt}>{opt}</option>
                    {/each}
                  </select>
                {:else}
                  <input
                    type="text"
                    bind:value={params[p.name]}
                    placeholder={p.defaultValue || 'Значение параметра'}
                  />
                {/if}
              </label>
            {/each}
          </div>
        {/if}

      </form>
    {/if}
    </div>
        <footer class="modal-footer">
          {#if slot.actionType}
            <button type="button" class="danger-btn" onclick={handleClear}>Очистить слот</button>
          {/if}
          <div class="spacer"></div>
          <button type="button" class="ghost" onclick={onclose}>Отмена</button>
          {#if currentDescriptor}<button type="submit" form="action-config-{slot.index}" class="save-btn">Сохранить</button>{/if}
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
    width: 100%; max-width: 720px; max-height: calc((100dvh - 32px) / var(--ui-zoom, 1)); min-height: 0; display: flex; flex-direction: column;
    box-shadow: 0 12px 36px rgba(0, 0, 0, 0.6); overflow: hidden;
  }
  .modal-header {
    flex-shrink: 0;
    display: flex; align-items: center; justify-content: space-between;
    padding: 14px 18px; border-bottom: 1px solid var(--line);
  }
  .modal-header h3 { margin: 0; font-size: 17px; font-weight: 600; }
  .close-btn {
    border: 0; background: transparent; color: var(--fg-muted);
    font-size: 16px; padding: 4px 8px; border-radius: 6px;
  }
  .close-btn:hover { color: var(--fg); background: var(--well); }

  .category-tabs {
    display: flex; flex-wrap: wrap; gap: 6px; padding: 10px 18px; background: var(--well);
    border-bottom: 1px solid var(--line);
  }
  .tab {
    padding: 6px 12px; font-size: 13px; border-radius: 8px; border: 0;
    background: transparent; color: var(--fg-muted); white-space: nowrap;
  }
  .tab.active { background: var(--panel); color: var(--fg); font-weight: 600; box-shadow: 0 0 0 1px var(--line); }

  .descriptors-grid {
    display: grid; grid-template-columns: repeat(2, minmax(0, 1fr)); gap: 8px;
    padding: 14px 18px;
  }
  .desc-card {
    min-width: 0;
    display: flex; align-items: center; gap: 10px; padding: 10px;
    border-radius: 10px; text-align: left; background: var(--well);
    border: 1px solid var(--line); transition: all 0.15s ease;
  }
  .desc-card:hover { border-color: var(--accent); }
  .desc-card.selected { border-color: var(--accent); background: rgba(var(--accent-rgb), 0.08); }
  .desc-icon { font-size: 20px; flex-shrink: 0; }
  .desc-info { display: flex; flex-direction: column; min-width: 0; }
  .desc-name { font-size: 13px; font-weight: 500; overflow-wrap: anywhere; }
  .desc-cat { font-size: 11px; }

  .config-form {
    padding: 16px 18px; display: flex; flex-direction: column; gap: 14px;
    border-top: 1px solid var(--line); background: var(--panel);
  }
  .form-row.dual { display: flex; gap: 12px; }
  .form-row.dual label { flex: 1; min-width: 0; display: flex; flex-direction: column; gap: 6px; }
  .form-row.dual label.icon-label { max-width: 90px; }
  .label-text { font-size: 12px; font-weight: 500; color: var(--fg-muted); }

  .params-section {
    display: flex; flex-direction: column; gap: 10px; padding: 12px;
    background: var(--well); border-radius: 10px; border: 1px solid var(--line);
  }
  .section-title { font-size: 12px; font-weight: 600; text-transform: uppercase; letter-spacing: 0.5px; color: var(--fg-muted); }
  .param-row { display: flex; flex-direction: column; gap: 6px; }

  .modal-footer {
    display: flex; align-items: center; flex-wrap: wrap; flex-shrink: 0; gap: 10px; padding: 14px 18px; border-top: 1px solid var(--line);
  }
  .modal-body { flex: 1 1 auto; min-height: 0; overflow-y: auto; overflow-x: hidden; overscroll-behavior: contain; scrollbar-gutter: stable; }
  .modal-body > .section-title { display: block; padding: 12px 18px 0; }
  .spacer { flex: 1; }
  .save-btn { background: var(--accent); color: var(--on-accent); border-color: var(--accent); font-weight: 600; }
  .danger-btn { background: transparent; color: var(--danger); border-color: var(--danger); font-size: 13px; }
  .danger-btn:hover { background: rgba(229, 72, 77, 0.15); }

  @media (max-width: 540px) {
    .descriptors-grid { grid-template-columns: 1fr; }
  }
</style>
