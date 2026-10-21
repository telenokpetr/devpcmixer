<script lang="ts">
  import { client } from '../client.svelte'

  let pin = $state('')

  // После блокировки старый PIN бесполезен: очищаем поле, чтобы ввести новый
  $effect(() => { if (client.pinLocked) pin = '' })

  function submit(e: Event) {
    e.preventDefault()
    if (pin.length === 6) client.pair(pin)
  }

  function back() {
    client.disconnect()
    client.status = 'idle'
  }
</script>

<section class="screen">
  <img src="/favicon.svg" alt="" width="64" height="64" style="border-radius: 14px; align-self: center" />
  <h1>Подключение</h1>
  <p class="muted">Агент «{client.agentName}» на {client.host}</p>
  <p>Введите PIN с ПК: кнопка 📱 в панели на ПК или пункт «Подключить планшет (PIN)…» в трее.</p>

  <form onsubmit={submit}>
    <input
      class="pin"
      bind:value={pin}
      inputmode="numeric"
      pattern="[0-9]*"
      maxlength="6"
      placeholder="000000"
      autocomplete="one-time-code"
    />
    {#if client.pairError}<p class="error">{client.pairError}</p>{/if}
    <button type="submit" disabled={pin.length !== 6}>Подключиться</button>
    <button type="button" class="ghost" onclick={back}>Другой адрес</button>
  </form>
</section>

<style>
  .screen { margin: auto; width: min(420px, 100%); padding: 24px 16px; display: flex; flex-direction: column; gap: 12px; }
  form { display: flex; flex-direction: column; gap: 12px; }
  .pin { font-size: 32px; letter-spacing: 0.4em; text-align: center; font-variant-numeric: tabular-nums; }
</style>
