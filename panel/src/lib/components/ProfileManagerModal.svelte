<script lang="ts">
  import { client } from '../client.svelte'

  let { onclose, embedded = false }: { onclose: () => void; embedded?: boolean } = $props()

  const snapshot = $derived(client.snapshot)
  const profiles = $derived(snapshot?.profiles ?? [])
  const activeProfileId = $derived(snapshot?.activeProfileId ?? '')
  const activeProfile = $derived(profiles.find(p => p.id === activeProfileId) ?? null)
  const activePageId = $derived(snapshot?.activePageId ?? '')

  let editingProfileId = $state<string | null>(null)
  let editingProfileName = $state('')
  let editingPageId = $state<string | null>(null)
  let editingPageName = $state('')

  let newProfileName = $state('')
  let showCreateProfileInput = $state(false)
  let newPageName = $state('')
  let showCreatePageInput = $state(false)

  function startRenameProfile(id: string, currentName: string) {
    editingProfileId = id
    editingProfileName = currentName
  }

  function commitRenameProfile(id: string) {
    if (editingProfileName.trim()) {
      client.renameProfile(id, editingProfileName.trim())
    }
    editingProfileId = null
  }

  function startRenamePage(id: string, currentName: string) {
    editingPageId = id
    editingPageName = currentName
  }

  function commitRenamePage(id: string) {
    if (editingPageName.trim()) {
      client.renamePage(id, editingPageName.trim(), activeProfileId)
    }
    editingPageId = null
  }

  function handleCreateProfile() {
    const name = newProfileName.trim()
    client.createProfile(name ? name : undefined)
    newProfileName = ''
    showCreateProfileInput = false
  }

  function handleCreatePage() {
    const name = newPageName.trim()
    client.createPage(activeProfileId, name ? name : undefined)
    newPageName = ''
    showCreatePageInput = false
  }

  function handleKeydown(e: KeyboardEvent) {
    if (e.key === 'Escape') onclose()
  }
</script>

<svelte:window onkeydown={handleKeydown} />

<div class="overlay" class:embedded onclick={() => { if (!embedded) onclose() }} role="presentation">
  <!-- svelte-ignore a11y_click_events_have_key_events -->
  <div class="modal" onclick={e => e.stopPropagation()} role={embedded ? "region" : "dialog"} aria-modal={embedded ? undefined : true} tabindex="-1">
    <header class="modal-header">
      <div class="header-title">
        <h3>Управление профилями и страницами</h3>
        <span class="muted header-sub">До 12 профилей · до 8 страниц на профиль</span>
      </div>
      <button type="button" class="close-btn" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>

    <div class="modal-body">
      <!-- Секция 1: Профили -->
      <section class="manager-section">
        <div class="section-top">
          <div class="section-title-box">
            <h4>Профили ({profiles.length}/12)</h4>
            <span class="muted">Наборы страниц, каналов и привязок к приложениям</span>
          </div>
          {#if profiles.length < 12}
            <button
              type="button"
              class="add-btn"
              onclick={() => { showCreateProfileInput = true }}
            >
              + Новый профиль
            </button>
          {/if}
        </div>

        {#if showCreateProfileInput}
          <div class="add-row">
            <input
              type="text"
              placeholder="Название нового профиля"
              bind:value={newProfileName}
              onkeydown={e => { if (e.key === 'Enter') handleCreateProfile(); if (e.key === 'Escape') showCreateProfileInput = false }}

            />
            <button type="button" class="btn primary" onclick={handleCreateProfile}>Создать</button>
            <button type="button" class="btn" onclick={() => { showCreateProfileInput = false }}>Отмена</button>
          </div>
        {/if}

        <div class="items-list">
          {#each profiles as p}
            <div class="item-card" class:active={p.id === activeProfileId}>
              <div class="item-main">
                <span class="item-icon">🗂️</span>
                {#if editingProfileId === p.id}
                  <input
                    type="text"
                    class="inline-edit"
                    bind:value={editingProfileName}
                    onkeydown={e => { if (e.key === 'Enter') commitRenameProfile(p.id); if (e.key === 'Escape') editingProfileId = null }}
                    onblur={() => commitRenameProfile(p.id)}
      
                  />
                {:else}
                  <div class="item-text" onclick={() => client.setProfile(p.id)} role="button" tabindex="0" onkeydown={e => { if (e.key === 'Enter') client.setProfile(p.id) }}>
                    <span class="item-name">{p.name}</span>
                    <span class="item-meta muted">{p.pages.length} стр.{p.id === activeProfileId ? ' · Активен' : ''}</span>
                  </div>
                {/if}
              </div>

              <div class="item-actions">
                {#if p.id !== activeProfileId}
                  <button type="button" class="btn small" onclick={() => client.setProfile(p.id)}>Выбрать</button>
                {/if}
                <button type="button" class="icon-btn" onclick={() => startRenameProfile(p.id, p.name)} title="Переименовать">✏️</button>
                {#if profiles.length < 12}
                  <button type="button" class="icon-btn" onclick={() => client.duplicateProfile(p.id)} title="Дублировать профиль">📋</button>
                {/if}
                {#if profiles.length > 1}
                  <button
                    type="button"
                    class="icon-btn danger"
                    onclick={() => {
                      if (confirm(`Удалить профиль "${p.name}"?`)) client.deleteProfile(p.id)
                    }}
                    title="Удалить профиль"
                  >
                    🗑️
                  </button>
                {/if}
              </div>
            </div>
          {/each}
        </div>
      </section>

      <!-- Секция 2: Страницы активного профиля -->
      {#if activeProfile}
        <section class="manager-section">
          <div class="section-top">
            <div class="section-title-box">
              <h4>Страницы профиля «{activeProfile.name}» ({activeProfile.pages.length}/8)</h4>
              <span class="muted">Экраны с 4 треками и 4 слотами действий</span>
            </div>
            {#if activeProfile.pages.length < 8}
              <button
                type="button"
                class="add-btn"
                onclick={() => { showCreatePageInput = true }}
              >
                + Добавить страницу
              </button>
            {/if}
          </div>

          {#if showCreatePageInput}
            <div class="add-row">
              <input
                type="text"
                placeholder="Название новой страницы"
                bind:value={newPageName}
                onkeydown={e => { if (e.key === 'Enter') handleCreatePage(); if (e.key === 'Escape') showCreatePageInput = false }}
  
              />
              <button type="button" class="btn primary" onclick={handleCreatePage}>Добавить</button>
              <button type="button" class="btn" onclick={() => { showCreatePageInput = false }}>Отмена</button>
            </div>
          {/if}

          <div class="items-list">
            {#each activeProfile.pages as pg, i}
              <div class="item-card" class:active={pg.id === activePageId}>
                <div class="item-main">
                  <span class="page-num-badge">{i + 1}</span>
                  {#if editingPageId === pg.id}
                    <input
                      type="text"
                      class="inline-edit"
                      bind:value={editingPageName}
                      onkeydown={e => { if (e.key === 'Enter') commitRenamePage(pg.id); if (e.key === 'Escape') editingPageId = null }}
                      onblur={() => commitRenamePage(pg.id)}
        
                    />
                  {:else}
                    <div class="item-text" onclick={() => client.setPage(pg.id)} role="button" tabindex="0" onkeydown={e => { if (e.key === 'Enter') client.setPage(pg.id) }}>
                      <span class="item-name">{pg.name}</span>
                      <span class="item-meta muted">
                        {pg.tracks.filter(t => t.channel).length} трек., {pg.actions.filter(a => a.actionType).length} действ.{pg.id === activePageId ? ' · Открыта' : ''}
                      </span>
                    </div>
                  {/if}
                </div>

                <div class="item-actions">
                  {#if pg.id !== activePageId}
                    <button type="button" class="btn small" onclick={() => client.setPage(pg.id)}>Открыть</button>
                  {/if}
                  <button
                    type="button"
                    class="icon-btn"
                    disabled={i === 0}
                    onclick={() => client.movePage(pg.id, -1, activeProfileId)}
                    title="Переместить влево"
                  >
                    ◀
                  </button>
                  <button
                    type="button"
                    class="icon-btn"
                    disabled={i === activeProfile.pages.length - 1}
                    onclick={() => client.movePage(pg.id, 1, activeProfileId)}
                    title="Переместить вправо"
                  >
                    ▶
                  </button>
                  <button type="button" class="icon-btn" onclick={() => startRenamePage(pg.id, pg.name)} title="Переименовать">✏️</button>
                  {#if activeProfile.pages.length > 1}
                    <button
                      type="button"
                      class="icon-btn danger"
                      onclick={() => {
                        if (confirm(`Удалить страницу "${pg.name}"?`)) client.deletePage(pg.id, activeProfileId)
                      }}
                      title="Удалить страницу"
                    >
                      🗑️
                    </button>
                  {/if}
                </div>
              </div>
            {/each}
          </div>
        </section>
      {/if}
    </div>

    <footer class="modal-footer">
      <div class="spacer"></div>
      <button type="button" class="btn primary" onclick={onclose}>Готово</button>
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
    background: var(--bg); border: 1px solid var(--line); border-radius: 16px;
    width: 100%; max-width: 660px; max-height: 85vh; display: flex; flex-direction: column;
    box-shadow: 0 20px 40px rgba(0, 0, 0, 0.6); overflow: hidden;
  }
  .modal-header {
    display: flex; align-items: center; justify-content: space-between;
    padding: 16px 20px; border-bottom: 1px solid var(--line); background: var(--panel);
  }
  .header-title { display: flex; flex-direction: column; gap: 2px; }
  .header-title h3 { margin: 0; font-size: 17px; font-weight: 600; }
  .header-sub { font-size: 12px; }
  .close-btn {
    background: transparent; border: 0; color: var(--fg-muted); font-size: 16px;
    cursor: pointer; padding: 4px 8px; border-radius: 6px;
  }
  .close-btn:hover { color: var(--fg); background: var(--well); }

  .modal-body {
    padding: 20px; overflow-y: auto; display: flex; flex-direction: column; gap: 24px;
  }

  .manager-section { display: flex; flex-direction: column; gap: 12px; }
  .section-top { display: flex; align-items: center; justify-content: space-between; }
  .section-title-box h4 { margin: 0 0 2px 0; font-size: 14px; font-weight: 600; }
  .section-title-box span { font-size: 12px; }

  .add-btn {
    padding: 5px 12px; font-size: 12px; font-weight: 500; border-radius: 8px;
    background: var(--well); border: 1px solid var(--line); color: var(--accent); cursor: pointer;
  }
  .add-btn:hover { background: var(--panel); border-color: var(--accent); }

  .add-row {
    display: flex; gap: 8px; align-items: center; padding: 8px 12px;
    background: var(--well); border: 1px dashed var(--accent); border-radius: 10px;
  }
  .add-row input {
    flex: 1; padding: 7px 10px; background: var(--panel); border: 1px solid var(--line);
    border-radius: 6px; color: var(--fg); font-size: 13px;
  }

  .items-list { display: flex; flex-direction: column; gap: 8px; }

  .item-card {
    display: flex; align-items: center; justify-content: space-between;
    padding: 10px 14px; background: var(--panel); border: 1px solid var(--line);
    border-radius: 10px; gap: 12px;
  }
  .item-card.active { border-color: var(--accent); background: rgba(124, 92, 255, 0.06); }

  .item-main { display: flex; align-items: center; gap: 12px; flex: 1; min-width: 0; }
  .item-icon { font-size: 16px; }
  .page-num-badge {
    width: 24px; height: 24px; border-radius: 6px; background: var(--well);
    display: inline-flex; align-items: center; justify-content: center;
    font-size: 12px; font-weight: 600; color: var(--fg-muted);
  }
  .item-card.active .page-num-badge { background: var(--accent); color: var(--on-accent); }

  .item-text { display: flex; flex-direction: column; cursor: pointer; min-width: 0; flex: 1; }
  .item-name { font-size: 14px; font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .item-meta { font-size: 11px; }

  .inline-edit {
    flex: 1; padding: 5px 8px; background: var(--bg); border: 1px solid var(--accent);
    border-radius: 6px; color: var(--fg); font-size: 13px;
  }

  .item-actions { display: flex; align-items: center; gap: 6px; }

  .btn {
    padding: 6px 12px; font-size: 12px; font-weight: 500; border-radius: 6px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg); cursor: pointer;
  }
  .btn:hover { background: var(--line); }
  .btn.small { padding: 4px 8px; font-size: 11px; }
  .btn.primary { background: var(--accent); color: var(--on-accent); border-color: var(--accent); font-weight: 600; }
  .btn.primary:hover { opacity: 0.9; }

  .icon-btn {
    padding: 4px 6px; font-size: 12px; background: transparent; border: 1px solid transparent;
    border-radius: 6px; color: var(--fg-muted); cursor: pointer;
  }
  .icon-btn:hover:not(:disabled) { background: var(--well); border-color: var(--line); color: var(--fg); }
  .icon-btn:disabled { opacity: 0.3; cursor: not-allowed; }
  .icon-btn.danger:hover:not(:disabled) { color: var(--danger); }

  .modal-footer {
    display: flex; align-items: center; padding: 12px 20px;
    border-top: 1px solid var(--line); background: var(--panel);
  }
  .spacer { flex: 1; }
</style>
