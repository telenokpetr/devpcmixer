<script lang="ts">
  import { client } from '../client.svelte'

  const u = $derived(client.update)
  let dismissed = $state('')
  let confirming = $state(false)

  const show = $derived(!!u && (u.available || u.busy) && dismissed !== u.latest)

  function install() {
    confirming = false
    client.updateInstall()
  }
</script>

{#if show && u}
  <aside class="update" role="status">
    {#if u.busy}
      <span>{u.status}</span>
    {:else}
      <span class="text"><b>Доступна версия {u.latest}</b> <span class="muted">(у вас {u.current})</span></span>
      {#if confirming}
        <span class="warn">Агент перезапустится, звук на секунду пропадёт.</span>
        <button type="button" class="primary" onclick={install}>Да, обновить</button>
        <button type="button" onclick={() => (confirming = false)}>Отмена</button>
      {:else}
        <button type="button" class="primary" onclick={() => (confirming = true)}>Обновить</button>
        <button type="button" onclick={() => (dismissed = u.latest ?? '')}>Позже</button>
      {/if}
    {/if}
  </aside>
{/if}

<style>
  .update { display: flex; flex-wrap: wrap; align-items: center; gap: 10px; margin: 8px 16px 0; padding: 10px 14px; background: var(--panel); border: 1px solid var(--accent); border-radius: var(--radius); font-size: 14px; }
  .text { flex: 1 1 200px; }
  .warn { color: var(--fg-muted); font-size: 13px; }
  .primary { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
</style>
