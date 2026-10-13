<script lang="ts">
  import { client } from '../client.svelte'
  import TrackSlot from './TrackSlot.svelte'
  import ActionSlot from './ActionSlot.svelte'
  import Metrics from './Metrics.svelte'

  // Локальные состояния кнопок-режимов. На этапе 1 переедут в агент.
  let mix = $state<'creator' | 'audience'>('creator')
  let link = $state(false)
  let muteAll = $state(false)

  type View = 'deck' | 'system'
  const VIEW_KEY = 'deckpanel.view'
  let view = $state<View>((() => {
    try { return localStorage.getItem(VIEW_KEY) === 'system' ? 'system' : 'deck' } catch { return 'deck' }
  })())
  function setView(v: View) {
    view = v
    try { localStorage.setItem(VIEW_KEY, v) } catch { /* приватный режим */ }
  }

  const profile = $derived(client.activeProfile)
  const page = $derived(client.activePage)
</script>

<header class="bar">
  <div class="title">
    <strong>{client.agentName}</strong>
    <span class="muted">v{client.agentVersion}{client.latencyMs !== null ? ` · ${client.latencyMs} мс` : ''}</span>
  </div>
  <div class="views" role="tablist">
    <button role="tab" aria-selected={view === 'deck'} class:active={view === 'deck'} onclick={() => setView('deck')}>Микшер</button>
    <button role="tab" aria-selected={view === 'system'} class:active={view === 'system'} onclick={() => setView('system')}>Система</button>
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
{:else if profile && page}
  <nav class="pages">
    {#each profile.pages as p, i}
      <button class:active={p.id === page.id} onclick={() => client.setPage(p.id)}>{i + 1}</button>
    {/each}
  </nav>

  <section class="deck">
    <div class="tracks">
      {#each page.tracks as t (t.index)}
        <TrackSlot track={t} {mix} {muteAll} />
      {/each}
    </div>
    <div class="actions">
      {#each page.actions as a (a.index)}
        <ActionSlot action={a} />
      {/each}
    </div>
    <aside class="side">
      <button class="mode" class:on={mix === 'creator'} onclick={() => (mix = 'creator')}>Creator</button>
      <button class="mode" class:on={mix === 'audience'} onclick={() => (mix = 'audience')}>Audience</button>
      <button class="mode" class:on={link} onclick={() => (link = !link)}>Link</button>
      <button class="mode danger" class:on={muteAll} onclick={() => (muteAll = !muteAll)}>Mute all</button>
    </aside>
  </section>
{/if}

<style>
  .bar { display: flex; align-items: center; justify-content: space-between; gap: 12px; padding: 10px 16px; border-bottom: 1px solid var(--line); }
  .title { display: flex; flex-direction: column; line-height: 1.2; }
  .views { display: flex; gap: 4px; padding: 3px; background: var(--well); border-radius: 12px; }
  .views button { border: 0; background: transparent; padding: 7px 16px; border-radius: 9px; font-weight: 500; }
  .views button.active { background: var(--panel); box-shadow: 0 0 0 1px var(--line); }
  .system { padding-top: 12px; }
  .pages { display: flex; gap: 8px; padding: 10px 16px; }
  .pages button { width: 44px; height: 36px; }
  .pages button.active { background: var(--accent); color: #000; border-color: var(--accent); }

  .deck {
    flex: 1; display: grid; gap: 12px; padding: 0 16px 16px;
    grid-template-columns: 1fr auto;
    grid-template-rows: 1fr auto;
    grid-template-areas: "tracks side" "actions side";
  }
  .tracks { grid-area: tracks; display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; min-height: 240px; }
  .actions { grid-area: actions; display: grid; grid-template-columns: repeat(4, 1fr); gap: 12px; }
  .side { grid-area: side; display: flex; flex-direction: column; gap: 10px; width: 120px; }
  .mode { height: 56px; }
  .mode.on { background: var(--accent); color: #000; border-color: var(--accent); }
  .mode.danger.on { background: var(--danger); border-color: var(--danger); color: #fff; }

  @media (max-width: 720px) {
    .deck { grid-template-columns: 1fr; grid-template-areas: "tracks" "actions" "side"; }
    .side { flex-direction: row; width: auto; }
    .side .mode { flex: 1; }
    .tracks { grid-template-columns: repeat(2, 1fr); }
    .actions { grid-template-columns: repeat(2, 1fr); }
  }
</style>
