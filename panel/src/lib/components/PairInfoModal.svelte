<script lang="ts">
  import { client } from '../client.svelte'

  let { onclose, embedded = false }: { onclose: () => void; embedded?: boolean } = $props()

  $effect(() => { client.requestPairInfo() })

  const info = $derived(client.pairInfo)
  const until = $derived(info ? new Date(info.expiresAt).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' }) : '')
</script>

<div class="overlay" class:embedded role="presentation" onclick={() => { if (!embedded) onclose() }}>
  <div class="modal" role={embedded ? "region" : "dialog"} aria-modal={embedded ? undefined : true} aria-label="Подключить устройство" tabindex="-1" onclick={e => e.stopPropagation()} onkeydown={e => e.key === 'Escape' && onclose()}>
    <h2>Подключить устройство</h2>
    {#if !info}
      <p class="muted">Запрашиваем PIN…</p>
    {:else}
      <p class="muted">Откройте приложение DeckPanel или адрес в браузере телефона или планшета (одна сеть Wi-Fi) и введите PIN.</p>
      <div class="pin num" aria-label="PIN">{info.pin}</div>
      <p class="muted small">Действует до {until}.</p>
      <p class="label">Адрес агента</p>
      <ul>
        {#each info.addresses as a}<li class="num">{a}</li>{/each}
        {#if info.addresses.length === 0}<li class="muted">Сетевых адресов не найдено: проверьте подключение ПК к сети</li>{/if}
      </ul>
    {/if}
    <div class="foot">
      <button type="button" onclick={onclose}>Готово</button>
    </div>
  </div>
</div>

<style>
  .overlay { position: fixed; inset: 0; background: rgba(0, 0, 0, 0.75); display: flex; align-items: center; justify-content: center; z-index: 1000; padding: 16px; }
  .modal { background: var(--panel); border: 1px solid var(--line); border-radius: 16px; width: 100%; max-width: 420px; padding: 20px; display: flex; flex-direction: column; gap: 10px; }
  h2 { margin: 0; font-size: 18px; }
  .pin { font-size: 44px; font-weight: 700; letter-spacing: 0.18em; text-align: center; padding: 12px 0; background: var(--well); border-radius: 12px; }
  .label { margin: 4px 0 0; font-size: 12px; color: var(--fg-muted); text-transform: uppercase; }
  ul { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 4px; font-size: 18px; }
  .small { font-size: 12px; margin: 0; }
  .num { font-variant-numeric: tabular-nums; }
  .foot { display: flex; justify-content: flex-end; margin-top: 6px; }
  .foot button { padding: 10px 18px; border-radius: 10px; border: 0; background: var(--accent); color: var(--on-accent); font-weight: 600; cursor: pointer; }
</style>
