<script lang="ts">
  import { client } from '../client.svelte'

  let host = $state(client.host)
  let name = $state(client.clientName)

  function submit(e: Event) {
    e.preventDefault()
    client.clientName = name.trim() || client.clientName
    client.connect(host.trim())
  }

  const statusText = $derived(
    client.status === 'connecting' ? 'Подключение…'
    : client.status === 'offline' ? 'Агент недоступен, повтор через 2 с'
    : 'Не подключено')
</script>

<section class="screen">
  <img src="/favicon.svg" alt="" width="64" height="64" style="border-radius: 14px; align-self: center" />
  <h1>DeckPanel</h1>
  <p class="muted">{statusText}</p>
  {#if client.lastError}<p class="error">{client.lastError}</p>{/if}

  <form onsubmit={submit}>
    <label>
      Адрес агента (хост:порт)
      <input bind:value={host} placeholder="192.168.1.10:4780" autocapitalize="off" spellcheck="false" />
    </label>
    <label>
      Имя этой панели
      <input bind:value={name} placeholder="Планшет" />
    </label>
    <button type="submit" disabled={client.status === 'connecting'}>Подключиться</button>
  </form>
  <p class="hint">Адрес и PIN показывает агент на ПК: трей → «Подключить планшет».</p>
</section>

<style>
  .screen { margin: auto; width: min(420px, 100%); padding: 24px 16px; display: flex; flex-direction: column; gap: 12px; }
  form { display: flex; flex-direction: column; gap: 12px; }
  label { display: flex; flex-direction: column; gap: 6px; font-size: 14px; color: var(--fg-muted); }
  .hint { font-size: 13px; color: var(--fg-muted); }
</style>
