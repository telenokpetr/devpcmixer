<script lang="ts">
  import { client } from '../client.svelte'
  import TrackSlot from './TrackSlot.svelte'
  import ActionSlot from './ActionSlot.svelte'
  import Metrics from './Metrics.svelte'
  import Apps from './Apps.svelte'

  type View = 'deck' | 'apps' | 'system'
  const VIEW_KEY = 'deckpanel.view'
  const VIEWS: { id: View; label: string }[] = [
    { id: 'deck', label: 'Микшер' },
    { id: 'apps', label: 'Приложения' },
    { id: 'system', label: 'Система' },
  ]

  let view = $state<View>((() => {
    try {
      const saved = localStorage.getItem(VIEW_KEY)
      return saved === 'system' || saved === 'apps' ? saved : 'deck'
    } catch { return 'deck' }
  })())

  function setView(v: View) {
    view = v
    try { localStorage.setItem(VIEW_KEY, v) } catch { /* приватный режим */ }
  }

  // Уровни сигнала нужны только на экране микшера, на остальных поток не гоняем.
  $effect(() => {
    if (view === 'deck') return client.watchVu()
  })

  const profile = $derived(client.activeProfile)
  const page = $derived(client.activePage)
  const mixer = $derived(client.mixer)
</script>

<header class="bar">
  <div class="title">
    <strong>{client.agentName}</strong>
    <span class="muted">v{client.agentVersion}{client.latencyMs !== null ? ` · ${client.latencyMs} мс` : ''}</span>
  </div>
  <div class="views" role="tablist">
    {#each VIEWS as v}
      <button role="tab" aria-selected={view === v.id} class:active={view === v.id} onclick={() => setView(v.id)}>{v.label}</button>
    {/each}
  </div>
  {#if client.snapshot && client.snapshot.profiles.length > 1}
    <select value={client.snapshot.activeProfileId} onchange={e => client.setProfile((e.target as HTMLSelectElement).value)}>
      {#each client.snapshot.profiles as p}<option value={p.id}>{p.name}</option>{/each}
    </select>
  {:else if profile}
    <span class="muted">{profile.name}</span>
  {/if}
</header>

{#if view === 'system'}
  <div class="system"><Metrics /></div>
{:else if view === 'apps'}
  <Apps />
{:else if profile && page}
  <nav class="pages">
    {#each profile.pages as p, i}
      <button class:active={p.id === page.id} onclick={() => client.setPage(p.id)}>{i + 1}</button>
    {/each}
    {#if mixer?.device}<span class="device muted" title="Устройство вывода по умолчанию">🔊 {mixer.device}</span>{/if}
  </nav>

  <section class="deck">
    <div class="tracks">
      {#each page.tracks as t (t.index)}
        <TrackSlot track={t} />
      {/each}
    </div>
    <div class="actions">
      {#each page.actions as a (a.index)}
        <ActionSlot action={a} />
      {/each}
    </div>
    <aside class="side">
      <button class="mode" class:on={mixer?.activeMix === 'creator'} onclick={() => client.setMix('creator')}>Creator</button>
      <button class="mode" class:on={mixer?.activeMix === 'audience'} onclick={() => client.setMix('audience')}>Audience</button>
      <button class="mode" class:on={mixer?.link} aria-pressed={mixer?.link} onclick={() => client.setLink(!mixer?.link)}>Link</button>
      <button class="mode danger" class:on={mixer?.muteAll} aria-pressed={mixer?.muteAll} onclick={() => client.setMuteAll(!mixer?.muteAll)}>Mute all</button>
    </aside>
  </section>

  {#if mixer?.activeMix === 'audience'}
    <p class="note muted">Audience: уровни сохраняются, но отдельного выхода для зрителей пока нет, на звук они не влияют.</p>
  {/if}
{/if}

<style>
  .bar { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 10px 16px; border-bottom: 1px solid var(--line); }
  .title { display: flex; flex-direction: column; line-height: 1.2; }
  .views { display: flex; gap: 4px; padding: 3px; background: var(--well); border-radius: 12px; }
  .views button { border: 0; background: transparent; padding: 7px 14px; border-radius: 9px; font-weight: 500; }
  .views button.active { background: var(--panel); box-shadow: 0 0 0 1px var(--line); }
  .system { padding-top: 12px; }
  .pages { display: flex; align-items: center; gap: 8px; padding: 10px 16px; }
  .pages button { width: 44px; height: 36px; }
  .pages button.active { background: var(--accent); color: #000; border-color: var(--accent); }
  .device { margin-left: auto; font-size: 13px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; }

  .deck {
    flex: 1; display: grid; gap: 12px; padding: 0 16px 16px;
    grid-template-columns: 1fr auto;
    grid-template-rows: 1fr auto;
    grid-template-areas: "tracks side" "actions side";
  }
  .tracks { grid-area: tracks; display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; min-height: 280px; }
  .actions { grid-area: actions; display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
  .side { grid-area: side; display: flex; flex-direction: column; gap: 10px; width: 120px; }
  .mode { height: 56px; }
  .mode.on { background: var(--accent); color: #000; border-color: var(--accent); }
  .mode.danger.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .note { padding: 0 16px 16px; font-size: 13px; }

  @media (max-width: 720px) {
    .deck { grid-template-columns: 1fr; grid-template-areas: "tracks" "actions" "side"; }
    .side { flex-direction: row; width: auto; }
    .side .mode { flex: 1; }
    .tracks { grid-template-columns: repeat(2, 1fr); }
    .actions { grid-template-columns: repeat(2, 1fr); }
    .views button { padding: 7px 10px; font-size: 14px; }
  }
</style>
