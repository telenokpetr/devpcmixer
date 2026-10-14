<script lang="ts">
  import { client } from '../client.svelte'
  import type { ActionSlot } from '../protocol'

  let {
    action,
    onedit,
  }: {
    action: ActionSlot
    onedit?: (slot: ActionSlot) => void
  } = $props()

  const slotState = $derived(client.getActionSlotState(action.index))
  const empty = $derived(!action.actionType)
  const isMetric = $derived(Boolean(action.actionType?.startsWith('metric.')))
  const icon = $derived(slotState?.icon || action.icon || (isMetric ? '📊' : '⚡'))
  const title = $derived(slotState?.title || action.name || '')
  const subtitle = $derived(slotState?.subtitle || '')
  const isActive = $derived(Boolean(slotState?.active))

  const metricPct = $derived.by(() => {
    if (!isMetric) return null
    const type = action.actionType!
    let val: number | null = null
    if (type === 'metric.cpu_load') val = client.metrics['cpu.load'] ?? null
    else if (type === 'metric.cpu_temp') val = client.metrics['cpu.temp'] ?? null
    else if (type === 'metric.gpu_load') val = client.metrics['gpu.load'] ?? null
    else if (type === 'metric.gpu_temp') val = client.metrics['gpu.temp'] ?? null
    else if (type === 'metric.ram_load') val = client.metrics['ram.load'] ?? null
    else if (type === 'metric.disk_activity') val = client.metrics['disk.activity'] ?? null
    else if (type === 'metric.sensor' && action.params?.sensor) {
      val = client.metrics[action.params.sensor] ?? null
    }

    if (val !== null && val !== undefined) {
      return Math.min(100, Math.max(0, val))
    }
    const m = subtitle.match(/(\d+)%/)
    return m ? parseInt(m[1], 10) : null
  })

  let pressed = $state(false)

  function handleClick() {
    if (empty) {
      onedit?.(action)
      return
    }

    pressed = true
    setTimeout(() => { pressed = false }, 180)

    if (isMetric && window.__deckSetView) {
      window.__deckSetView('system')
    }
    client.runAction(action.index)
  }

  function handleEditClick(e: MouseEvent) {
    e.stopPropagation()
    onedit?.(action)
  }
</script>

<div class="slot-container">
  <button
    type="button"
    class="slot"
    class:empty
    class:active={isActive}
    class:pressed
    class:metric-slot={isMetric}
    onclick={handleClick}
    title={action.actionType ? `${action.name} (${action.actionType})` : 'Нажмите, чтобы настроить кнопку'}
  >
    {#if empty}
      <span class="plus-icon">+</span>
      <span class="empty-label">Настроить</span>
    {:else}
      <div class="slot-content">
        <span class="icon">{icon}</span>
        <div class="text-group">
          <span class="name">{title}</span>
          {#if subtitle}
            <span class="sub" class:metric-sub={isMetric} class:muted={!isMetric}>{subtitle}</span>
          {/if}
        </div>
      </div>

      {#if isMetric && metricPct !== null}
        <div class="metric-progress-track">
          <div
            class="metric-progress-bar"
            class:alert={isActive}
            style:width="{metricPct}%"
          ></div>
        </div>
      {/if}

      {#if isActive && !isMetric}
        <span class="active-dot"></span>
      {/if}
    {/if}
  </button>

  {#if !empty && onedit}
    <button
      type="button"
      class="edit-trigger"
      onclick={handleEditClick}
      title="Изменить кнопку"
      aria-label="Изменить кнопку"
    >
      ⚙
    </button>
  {/if}
</div>

<style>
  .slot-container {
    position: relative;
    width: 100%;
    height: 76px;
  }

  .slot {
    width: 100%;
    height: 100%;
    border-radius: 12px;
    display: flex;
    align-items: center;
    justify-content: center;
    padding: 8px 10px;
    background: var(--panel);
    border: 1px solid var(--line);
    color: var(--fg);
    position: relative;
    overflow: hidden;
    transition: transform 0.08s ease, border-color 0.15s ease, box-shadow 0.15s ease;
  }

  .slot:hover {
    border-color: var(--fg-muted);
  }

  .slot.pressed {
    transform: scale(0.96);
  }

  .slot.empty {
    border-style: dashed;
    background: transparent;
    flex-direction: column;
    gap: 2px;
    color: var(--fg-muted);
  }
  .slot.empty:hover {
    border-color: var(--accent);
    color: var(--fg);
  }
  .plus-icon { font-size: 20px; font-weight: 300; line-height: 1; }
  .empty-label { font-size: 11px; }

  .slot-content {
    display: flex;
    align-items: center;
    gap: 10px;
    width: 100%;
    min-width: 0;
  }

  .icon {
    font-size: 24px;
    flex-shrink: 0;
    line-height: 1;
    display: flex;
    align-items: center;
    justify-content: center;
    width: 32px;
    height: 32px;
  }

  .text-group {
    display: flex;
    flex-direction: column;
    min-width: 0;
    text-align: left;
    flex: 1;
  }

  .name {
    font-size: 13px;
    font-weight: 600;
    line-height: 1.2;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .sub {
    font-size: 11px;
    line-height: 1.2;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    margin-top: 2px;
  }

  .metric-sub {
    font-weight: 600;
    color: var(--accent);
    font-variant-numeric: tabular-nums;
  }

  /* Активное динамическое состояние кнопки */
  .slot.active {
    border-color: var(--accent);
    box-shadow: 0 0 12px rgba(255, 200, 61, 0.25);
    background: linear-gradient(180deg, var(--panel) 0%, rgba(255, 200, 61, 0.08) 100%);
  }

  .slot.metric-slot.active {
    border-color: var(--danger);
    box-shadow: 0 0 12px rgba(229, 72, 77, 0.25);
    background: linear-gradient(180deg, var(--panel) 0%, rgba(229, 72, 77, 0.12) 100%);
  }

  .metric-progress-track {
    position: absolute;
    bottom: 0;
    left: 0;
    right: 0;
    height: 3px;
    background: rgba(255, 255, 255, 0.08);
  }

  .metric-progress-bar {
    height: 100%;
    background: var(--accent);
    transition: width 150ms ease;
  }
  .metric-progress-bar.alert {
    background: var(--danger);
  }

  .active-dot {
    position: absolute;
    bottom: 6px;
    right: 6px;
    width: 6px;
    height: 6px;
    border-radius: 50%;
    background: var(--accent);
    box-shadow: 0 0 6px var(--accent);
  }

  .edit-trigger {
    position: absolute;
    top: 4px;
    right: 4px;
    width: 22px;
    height: 22px;
    padding: 0;
    border-radius: 6px;
    background: rgba(15, 17, 21, 0.8);
    border: 1px solid var(--line);
    color: var(--fg-muted);
    font-size: 11px;
    display: flex;
    align-items: center;
    justify-content: center;
    opacity: 0;
    transition: opacity 0.15s ease, color 0.15s ease;
    z-index: 2;
    cursor: pointer;
  }

  .slot-container:hover .edit-trigger,
  .edit-trigger:focus {
    opacity: 1;
  }

  .edit-trigger:hover {
    color: var(--fg);
    border-color: var(--fg-muted);
  }
</style>
