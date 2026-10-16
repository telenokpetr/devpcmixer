<script lang="ts">
  import { client } from '../client.svelte'
  import { ui, type View } from '../ui.svelte'
  import type { ActionSlot as ActionSlotType, TrackSlot as TrackSlotType } from '../protocol'
  import TrackSlot from './TrackSlot.svelte'
  import ActionSlot from './ActionSlot.svelte'
  import ActionEditorModal from './ActionEditorModal.svelte'
  import TrackEditorModal from './TrackEditorModal.svelte'
  import ObsModal from './ObsModal.svelte'
  import DeviceSelectorModal from './DeviceSelectorModal.svelte'
  import Metrics from './Metrics.svelte'
  import Apps from './Apps.svelte'
  import QuickMix from './QuickMix.svelte'
  import Monitors from './Monitors.svelte'
  import Tools from './Tools.svelte'
  import MicFx from './MicFx.svelte'
  import UpdateBanner from './UpdateBanner.svelte'
  import MetricsBlock from './MetricsBlock.svelte'
  import ProfileManagerModal from './ProfileManagerModal.svelte'
  import PairInfoModal from './PairInfoModal.svelte'
  import DesignModal from './DesignModal.svelte'
  import { design, BLOCK_NAMES, MIN_COLS, MIN_BLOCK_H, type BlockId } from '../design.svelte'

  const VIEWS: { id: View; label: string; icon: string }[] = [
    { id: 'deck', label: 'Микшер', icon: '🎚️' },
    { id: 'apps', label: 'Приложения', icon: '🧩' },
    { id: 'mic', label: 'Микрофон', icon: '🎙️' },
    { id: 'monitors', label: 'Мониторы', icon: '🖥️' },
    { id: 'tools', label: 'Инструменты', icon: '⚡' },
    { id: 'system', label: 'Система', icon: '📊' },
  ]

  const view = $derived(ui.view)

  let editingSlot = $state<ActionSlotType | null>(null)
  let editingTrack = $state<TrackSlotType | null>(null)
  let showObsModal = $state(false)
  let showDeviceModal = $state(false)
  let showProfileModal = $state(false)
  let showPairModal = $state(false)
  let showDesignModal = $state(false)

  let board = $state<HTMLElement>()
  let dragId = $state<BlockId | null>(null)

  /** Слушает движение указателя на окне до отпускания; возвращает снятие слушателей. */
  function track(move: (e: PointerEvent) => void, done?: () => void) {
    const end = () => {
      window.removeEventListener('pointermove', move)
      window.removeEventListener('pointerup', end)
      window.removeEventListener('pointercancel', end)
      done?.()
    }
    window.addEventListener('pointermove', move)
    window.addEventListener('pointerup', end)
    window.addEventListener('pointercancel', end)
  }

  /** Перетаскивание: блок встаёт на место того блока, над которым находится палец или курсор. */
  function startDrag(e: PointerEvent, id: BlockId) {
    e.preventDefault()
    dragId = id
    track(ev => {
      const el = document.elementFromPoint(ev.clientX, ev.clientY)?.closest<HTMLElement>('[data-block]')
      const target = el?.dataset.block as BlockId | undefined
      if (target && target !== id) design.moveBlock(id, target)
    }, () => (dragId = null))
  }

  /** Изменение размера: ширина по колонкам сетки из 12, высота свободная. */
  function startResize(e: PointerEvent, id: BlockId) {
    e.preventDefault()
    const box = (e.currentTarget as HTMLElement).parentElement!
    const colW = (board?.clientWidth ?? 12) / 12
    const startX = e.clientX, startY = e.clientY
    const startW = design.value.layout[id].w * colW, startH = box.offsetHeight
    track(ev => {
      const w = Math.min(12, Math.max(MIN_COLS, Math.round((startW + ev.clientX - startX) / colW)))
      const h = Math.max(MIN_BLOCK_H, Math.round(startH + ev.clientY - startY))
      design.resizeBlock(id, { w, h })
    })
  }

  function setView(v: View) {
    ui.setView(v)
  }

  // Уровни сигнала и датчики метрик нужны на экране микшера
  $effect(() => {
    if (view === 'deck') {
      const unwatchVu = client.watchVu()
      const unwatchMetrics = client.watchMetrics()
      return () => {
        unwatchVu()
        unwatchMetrics()
      }
    }
  })

  const profile = $derived(client.activeProfile)
  const page = $derived(client.activePage)
  // при смене профиля подхватываем его оформление и раскладку (если включено «для каждого профиля»)
  $effect(() => { design.useProfile(profile?.id ?? null) })
  const mixer = $derived(client.mixer)
  const obs = $derived(client.obs)
  const media = $derived(client.media)
  const discord = $derived(client.discord)
  const audienceDevice = $derived(client.audienceDevice)
</script>

<header class="bar">
  <div class="title">
    <div class="brand-row">
      <img class="brand-icon" src="/favicon.svg" alt="" width="22" height="22" />
      <strong>{client.agentName}</strong>
      <button
        type="button"
        class="obs-badge"
        class:connected={obs?.connected}
        class:streaming={obs?.streaming}
        class:recording={obs?.recording}
        onclick={() => (showObsModal = true)}
        title="Настройки OBS Studio"
      >
        {#if obs?.recording}
          <span class="dot rec"></span> REC
        {:else if obs?.streaming}
          <span class="dot live"></span> LIVE
        {:else if obs?.connected}
          <span class="dot ok"></span> OBS
        {:else}
          <span class="dot"></span> OBS
        {/if}
      </button>

      {#if discord}
        <button
          type="button"
          class="discord-badge"
          class:connected={discord.connected}
          class:muted={discord.muted}
          class:deafened={discord.deafened}
          onclick={() => client.runActionDirect('discord:mute_toggle')}
          title="{discord.connected ? `Discord: @${discord.username ?? ''} (${discord.muted ? 'Микрофон заглушен' : 'Микрофон активен'})` : 'Discord: клик = переключить Mute (хоткей)'}"
        >
          <span class="dot" class:ok={discord.connected && !discord.muted} class:rec={discord.muted}></span>
          {#if discord.muted}
            🔇 MUTE
          {:else if discord.deafened}
            🔕 DEAF
          {:else}
            DISCORD
          {/if}
        </button>
      {/if}
    </div>
    <span class="muted">v{client.agentVersion}{client.latencyMs !== null ? ` · ${client.latencyMs} мс` : ''}</span>
  </div>
  <div class="views" role="tablist">
    {#each VIEWS as v}
      <button role="tab" aria-selected={view === v.id} class:active={view === v.id} onclick={() => setView(v.id)}><span class="ico" aria-hidden="true">{v.icon}</span><span class="lbl">{v.label}</span></button>
    {/each}
  </div>
  <div class="profile-box">
    {#if client.snapshot && client.snapshot.profiles.length > 1}
      <select value={client.snapshot.activeProfileId} onchange={e => client.setProfile((e.target as HTMLSelectElement).value)}>
        {#each client.snapshot.profiles as p}<option value={p.id}>{p.name}</option>{/each}
      </select>
    {:else if profile}
      <span class="muted profile-name">{profile.name}</span>
    {/if}
    {#if view === 'deck'}
      <button type="button" class="profile-manage-btn" class:on={ui.editLayout} onclick={() => (ui.editLayout = !ui.editLayout)} title="Раскладка: переставить и растянуть блоки" aria-label="Раскладка" aria-pressed={ui.editLayout}>✥</button>
    {/if}
    <button type="button" class="profile-manage-btn" onclick={() => (showDesignModal = true)} title="Оформление: тема, цвета, размер" aria-label="Оформление">🎨</button>
    <a class="profile-manage-btn help-link" href="/help.html" target="_blank" rel="noopener" title="Руководство пользователя" aria-label="Руководство пользователя">?</a>
    <button
      type="button"
      class="profile-manage-btn"
      onclick={() => (showPairModal = true)}
      title="Подключить телефон или планшет: PIN и адрес"
    >
      📱
    </button>
    <button
      type="button"
      class="profile-manage-btn"
      onclick={() => (showProfileModal = true)}
      title="Управление профилями и страницами"
    >
      ⚙
    </button>
  </div>
</header>

<UpdateBanner />

{#if view === 'system'}
  <div class="system"><Metrics />
    <p class="muted updline">Версия агента {client.update?.current ?? client.agentVersion}. {client.update?.status ?? ''}
      <button type="button" onclick={() => client.updateCheck()}>Проверить обновления</button></p>
  </div>
{:else if view === 'apps'}
  <Apps />
{:else if view === 'monitors'}
  <Monitors />
{:else if view === 'tools'}
  <Tools />
{:else if view === 'mic'}
  <MicFx />
{:else if profile && page}
  <nav class="pages">
    {#each profile.pages as p, i}
      <button class:active={p.id === page.id} onclick={() => client.setPage(p.id)}>{i + 1}</button>
    {/each}

    {#if media?.title}
      <div class="media-ticker" title="{media.artist ? media.artist + ' — ' : ''}{media.title}">
        <span class="media-icon">{media.isPlaying ? '▶' : '⏸'}</span>
        <span class="media-title"><strong>{media.title}</strong>{#if media.artist}<span class="muted"> · {media.artist}</span>{/if}</span>
        <div class="mini-controls">
          <button type="button" class="mini-btn" onclick={() => client.runActionDirect('media:prev')} title="Назад">⏮</button>
          <button type="button" class="mini-btn" onclick={() => client.runActionDirect('media:play_pause')} title="Пауза/Пуск">{media.isPlaying ? '⏸' : '▶'}</button>
          <button type="button" class="mini-btn" onclick={() => client.runActionDirect('media:next')} title="Вперёд">⏭</button>
        </div>
      </div>
    {/if}

    <button
      type="button"
      class="device-pill"
      onclick={() => (showDeviceModal = true)}
      title="Настройка аудиоустройств и выхода Audience"
    >
      <span class="dev-main">🔊 {mixer?.device ?? 'Аудио'}</span>
      {#if audienceDevice}
        <span class="dev-aud" title="Выход Audience в OBS: {audienceDevice.name}">👥 {audienceDevice.name}</span>
      {/if}
    </button>
  </nav>

  <div class="board" class:editing={ui.editLayout} bind:this={board}>
    {#each design.blocks.filter(b => b !== 'metrics' || design.value.showMetrics) as id (id)}
      {@const l = design.value.layout[id]}
      <div
        class="block block-{id}"
        class:dragging={dragId === id}
        data-block={id}
        style:--w={l.w}
        style:--h="{l.h}px"
      >
        {#if id === 'quickmix'}
          <QuickMix />
        {:else if id === 'metrics'}
          <MetricsBlock />
        {:else if id === 'tracks'}
          <div class="tracks">
            {#each page.tracks as t (t.index)}
              <TrackSlot track={t} onedit={slot => (editingTrack = slot)} />
            {/each}
          </div>
        {:else if id === 'actions'}
          <div class="actions">
            {#each page.actions as a (a.index)}
              <ActionSlot action={a} onedit={slot => (editingSlot = slot)} />
            {/each}
          </div>
        {:else}
          <aside class="side" class:row={l.w >= 6}>
            <button class="mode" class:on={mixer?.activeMix === 'creator'} aria-pressed={mixer?.activeMix === 'creator'} onclick={() => client.setMix('creator')}>
              <svg class="mi" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" fill="none" viewBox="0 0 24 24" aria-hidden="true"><path d="M4 15v-3a8 8 0 0 1 16 0v3" /><rect x="3" y="14" width="4.5" height="6.5" rx="1.6" /><rect x="16.5" y="14" width="4.5" height="6.5" rx="1.6" /></svg>
              <span class="mt"><b>Creator</b><small>Я слышу</small></span>
            </button>
            <button class="mode" class:on={mixer?.activeMix === 'audience'} aria-pressed={mixer?.activeMix === 'audience'} onclick={() => client.setMix('audience')}>
              <svg class="mi" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" fill="none" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="2" /><path d="M7.8 7.8a6 6 0 0 0 0 8.4M16.2 7.8a6 6 0 0 1 0 8.4M4.9 4.9a10 10 0 0 0 0 14.2M19.1 4.9a10 10 0 0 1 0 14.2" /></svg>
              <span class="mt"><b>Audience</b><small>Слышат зрители</small></span>
            </button>
            <button class="mode" class:on={mixer?.link} aria-pressed={mixer?.link} onclick={() => client.setLink(!mixer?.link)}>
              <svg class="mi" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" fill="none" viewBox="0 0 24 24" aria-hidden="true"><path d="M10 14a4.5 4.5 0 0 0 6.4 0l3-3a4.5 4.5 0 0 0-6.4-6.4l-1 1" /><path d="M14 10a4.5 4.5 0 0 0-6.4 0l-3 3a4.5 4.5 0 0 0 6.4 6.4l1-1" /></svg>
              <span class="mt"><b>Link</b><small>{mixer?.link ? 'Вместе: вкл' : 'Вместе: выкл'}</small></span>
            </button>
            <button class="mode danger" class:on={mixer?.muteAll} aria-pressed={mixer?.muteAll} onclick={() => client.setMuteAll(!mixer?.muteAll)}>
              <svg class="mi" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" fill="none" viewBox="0 0 24 24" aria-hidden="true"><path d="M11 5 6 9H3v6h3l5 4z" /><path d="m16 9 5 6M21 9l-5 6" /></svg>
              <span class="mt"><b>Mute all</b><small>{mixer?.muteAll ? 'Звук выключен' : 'Выключить всё'}</small></span>
            </button>
          </aside>
        {/if}

        {#if ui.editLayout}
          <div class="edit-shield"></div>
          <div class="grip" role="button" tabindex="-1" aria-label="Перетащить блок «{BLOCK_NAMES[id]}»" onpointerdown={e => startDrag(e, id)}>⠿ {BLOCK_NAMES[id]}</div>
          <div class="resize" role="button" tabindex="-1" aria-label="Изменить размер блока «{BLOCK_NAMES[id]}»" onpointerdown={e => startResize(e, id)}></div>
        {/if}
      </div>
    {/each}
  </div>

  {#if ui.editLayout}
    <div class="edit-bar">
      <span class="muted">Тяните за ⠿, чтобы переставить блок, и за угол, чтобы изменить размер.</span>
      <button type="button" onclick={() => design.resetLayout()}>Сбросить раскладку</button>
      <button type="button" class="primary" onclick={() => (ui.editLayout = false)}>Готово</button>
    </div>
  {/if}

  {#if mixer?.activeMix === 'audience'}
    {#if audienceDevice}
      <p class="note ok-note">
        Audience: микс зрителей выводится на <strong>{audienceDevice.name}</strong>. В OBS укажите это устройство источником звука.
        <button type="button" class="link-btn" onclick={() => (showDeviceModal = true)}>Сменить</button>
      </p>
    {:else}
      <p class="note muted">
        Audience: отдельный аудиовыход не выбран (уровни сохраняются).
        <button type="button" class="link-btn" onclick={() => (showDeviceModal = true)}>Выбрать устройство (например, VB-Cable)</button>
      </p>
    {/if}
  {/if}
{/if}

{#if editingSlot && page}
  <ActionEditorModal
    slot={editingSlot}
    pageId={page.id}
    onclose={() => (editingSlot = null)}
  />
{/if}

{#if editingTrack && page}
  <TrackEditorModal
    track={editingTrack}
    pageId={page.id}
    onclose={() => (editingTrack = null)}
  />
{/if}

{#if showObsModal}
  <ObsModal onclose={() => (showObsModal = false)} />
{/if}

{#if showDeviceModal}
  <DeviceSelectorModal onclose={() => (showDeviceModal = false)} />
{/if}

{#if showDesignModal}
  <DesignModal onclose={() => (showDesignModal = false)} />
{/if}

{#if showPairModal}
  <PairInfoModal onclose={() => (showPairModal = false)} />
{/if}

{#if showProfileModal}
  <ProfileManagerModal onclose={() => (showProfileModal = false)} />
{/if}

<style>
  .bar { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 10px 16px; border-bottom: 1px solid var(--line); }
  .profile-box { display: flex; align-items: center; gap: 6px; }
  .profile-name { font-size: 13px; font-weight: 500; }
  .help-link { text-decoration: none; font-weight: 700; display: inline-flex; align-items: center; }
  .profile-manage-btn {
    padding: 3px 7px; font-size: 13px; border-radius: 6px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg-muted); cursor: pointer;
    line-height: 1;
  }
  .profile-manage-btn:hover { color: var(--fg); border-color: var(--accent); }
  .title { display: flex; flex-direction: column; line-height: 1.2; }
  .brand-row { display: flex; align-items: center; gap: 8px; }
  .brand-icon { border-radius: 5px; flex-shrink: 0; }

  .obs-badge {
    padding: 2px 7px; font-size: 11px; font-weight: 600; border-radius: 6px;
    display: inline-flex; align-items: center; gap: 5px; height: 22px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg-muted);
  }
  .obs-badge:hover { color: var(--fg); border-color: var(--fg-muted); }
  .obs-badge.connected { color: var(--fg); border-color: rgba(70, 194, 138, 0.4); }
  .obs-badge.streaming { background: rgba(59, 130, 246, 0.2); color: #60a5fa; border-color: #3b82f6; }
  .obs-badge.recording { background: rgba(229, 72, 77, 0.2); color: var(--danger); border-color: var(--danger); }

  .discord-badge {
    padding: 2px 7px; font-size: 11px; font-weight: 600; border-radius: 6px;
    display: inline-flex; align-items: center; gap: 5px; height: 22px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg-muted);
    cursor: pointer;
  }
  .discord-badge:hover { color: var(--fg); border-color: var(--fg-muted); }
  .discord-badge.connected { color: #8ea1e1; border-color: rgba(142, 161, 225, 0.4); }
  .discord-badge.muted { background: rgba(229, 72, 77, 0.2); color: var(--danger); border-color: var(--danger); }
  .discord-badge.deafened { background: rgba(255, 149, 0, 0.2); color: #ff9500; border-color: #ff9500; }

  .dot { width: 6px; height: 6px; border-radius: 50%; background: var(--fg-muted); }
  .dot.ok { background: var(--ok); }
  .dot.live { background: #3b82f6; box-shadow: 0 0 6px #3b82f6; }
  .dot.rec { background: var(--danger); box-shadow: 0 0 6px var(--danger); animation: pulse 1s infinite alternate; }

  @keyframes pulse {
    from { opacity: 0.6; }
    to { opacity: 1; }
  }

  .views { overflow-x: auto; scrollbar-width: none; min-width: 0; max-width: 100%; -webkit-overflow-scrolling: touch; display: flex; gap: 4px; padding: 3px; background: var(--well); border: 1px solid var(--line); border-radius: var(--radius); }
  .views button { border: 0; background: transparent; padding: 7px 14px; border-radius: 10px; font-weight: 500; display: flex; align-items: center; gap: 6px; }
  .views button.active { background: rgba(var(--accent-rgb), 0.16); color: var(--accent-hi); box-shadow: 0 0 0 1px rgba(var(--accent-rgb), 0.45); }
  .views::-webkit-scrollbar { display: none; }
  .views button { flex: 0 0 auto; white-space: nowrap; }
  .views .ico { display: none; }
  /* Телефон: вкладки внизу экрана, как в макете NRA */
  @media (max-width: 900px) {
    .views {
      position: fixed; left: 0; right: 0; bottom: 0; z-index: 30; justify-content: space-around; gap: 0;
      border-radius: 0; border-width: 1px 0 0; padding: 6px 6px calc(6px + env(safe-area-inset-bottom, 0px));
      background: color-mix(in srgb, var(--bg) 96%, transparent); backdrop-filter: blur(10px);
    }
    .views button { flex: 1; flex-direction: column; gap: 2px; padding: 4px 2px; font-size: 10.5px; letter-spacing: .06em; color: var(--fg-muted); background: transparent; }
    .views button.active { background: transparent; box-shadow: none; color: var(--accent-hi); }
    .views .ico { display: block; font-size: 20px; line-height: 1; }
    :global(.app) { padding-bottom: 72px; }
  }
  .system { padding-top: 12px; }
  .pages { display: flex; align-items: center; gap: 8px; padding: 10px 16px; }
  .pages button { width: 44px; height: 36px; }
  .pages button.active { background: var(--accent); color: var(--on-accent); border-color: var(--accent); }

  .media-ticker {
    display: flex; align-items: center; gap: 8px; padding: 4px 10px;
    background: var(--well); border: 1px solid var(--line); border-radius: 8px;
    font-size: 12px; max-width: 380px; overflow: hidden;
  }
  .media-icon { font-size: 11px; color: var(--accent); }
  .media-title { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; flex: 1; }
  .mini-controls { display: flex; gap: 2px; }
  .mini-btn {
    padding: 2px 6px; font-size: 11px; height: 24px; border-radius: 4px;
    background: var(--panel); border: 1px solid var(--line);
  }

  .device-pill {
    margin-left: auto;
    display: inline-flex;
    align-items: center;
    gap: 8px;
    padding: 5px 10px;
    background: var(--well);
    border: 1px solid var(--line);
    border-radius: 8px;
    font-size: 12px;
    cursor: pointer;
    max-width: 340px;
    color: var(--fg);
  }
  .device-pill:hover { border-color: var(--accent); }
  .dev-main { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; font-weight: 500; }
  .dev-aud {
    padding: 1px 6px;
    background: rgba(124, 92, 255, 0.15);
    border: 1px solid rgba(124, 92, 255, 0.35);
    color: var(--accent);
    border-radius: 4px;
    font-size: 11px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .board { display: grid; grid-template-columns: repeat(12, minmax(0, 1fr)); gap: 12px; padding: 0 16px 16px; align-items: stretch; }
  .block { grid-column: span var(--w); min-height: var(--h); position: relative; min-width: 0; display: flex; flex-direction: column; }
  .block > :global(:first-child) { flex: 1; }
  .block-tracks { min-height: max(var(--h), 280px); }
  .tracks { display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
  .actions { display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
  .side { display: flex; flex-direction: column; gap: 10px; }
  .side.row { flex-direction: row; }
  .side.row .mode { flex: 1; }
  .editing .block { outline: 2px dashed rgba(var(--accent-rgb), 0.6); outline-offset: 3px; border-radius: var(--radius); }
  .block.dragging { opacity: 0.55; outline-style: solid; }
  .edit-shield { position: absolute; inset: 0; z-index: 5; background: rgba(var(--accent-rgb), 0.06); border-radius: var(--radius); }
  .grip {
    position: absolute; top: 4px; left: 4px; z-index: 6; padding: 4px 10px; font-size: 12px; font-weight: 600;
    background: var(--accent); color: var(--on-accent); border-radius: 8px; cursor: grab; touch-action: none; user-select: none;
  }
  .resize {
    position: absolute; right: 0; bottom: 0; z-index: 6; width: 28px; height: 28px; cursor: nwse-resize; touch-action: none;
    background: linear-gradient(135deg, transparent 50%, var(--accent) 50%); border-bottom-right-radius: var(--radius);
  }
  .edit-bar { display: flex; align-items: center; gap: 8px; flex-wrap: wrap; padding: 0 16px 16px; font-size: 13px; }
  .edit-bar .muted { flex: 1; min-width: 200px; }
  .edit-bar .primary { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
  .profile-manage-btn.on { color: var(--on-accent); background: var(--accent); border-color: var(--accent); }
  .mode { min-height: 64px; display: flex; align-items: center; justify-content: flex-start; gap: 10px; padding: 8px 12px; text-align: left; }
  .mode .mi { width: 26px; height: 26px; flex-shrink: 0; }
  .mode .mt { display: flex; flex-direction: column; line-height: 1.2; min-width: 0; }
  .mode .mt b { font-size: 15px; font-weight: 700; letter-spacing: .02em; }
  .mode .mt small { font-size: 11px; font-weight: 500; opacity: .7; }
  .mode.on small { opacity: .9; }
  .side:not(.row) .mode { flex: 1; }
  .mode.on { background: var(--accent); color: var(--on-accent); border-color: var(--accent); }
  .mode.danger.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .note { padding: 0 16px 16px; font-size: 13px; }
  .ok-note { color: var(--ok); }
  .link-btn {
    background: transparent;
    border: 0;
    color: var(--accent);
    text-decoration: underline;
    cursor: pointer;
    font-size: inherit;
    padding: 0 4px;
  }
  .link-btn:hover { color: var(--fg); }

  @media (max-width: 720px) {
    .block { grid-column: 1 / -1; }
    .side { flex-direction: row; }
    .side .mode { flex: 1; }
    .tracks { grid-template-columns: repeat(2, 1fr); }
    .actions { grid-template-columns: repeat(2, 1fr); }
    .views button { padding: 7px 10px; font-size: 14px; }
    .media-ticker { max-width: 200px; }
  }
</style>
