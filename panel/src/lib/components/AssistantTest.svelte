<script lang="ts">
  import { client } from '../client.svelte'

  let phrase = $state('')
  let busy = $state(false)
  let result = $state<{ ok: boolean; reply: string } | null>(null)

  async function run() {
    const text = phrase.trim()
    if (!text || busy) return
    busy = true
    result = await client.voiceCommand(text)
    busy = false
    try {
      if (result.reply && 'speechSynthesis' in window) {
        const u = new SpeechSynthesisUtterance(result.reply)
        u.lang = 'ru-RU'
        speechSynthesis.cancel(); speechSynthesis.speak(u)
      }
    } catch { /* озвучка недоступна: ответ виден текстом */ }
  }
</script>

<form class="assistant-test" onsubmit={e => { e.preventDefault(); run() }}>
  <input bind:value={phrase} maxlength="300" placeholder="Например: громкость игры тридцать" aria-label="Фраза для голосового помощника" />
  <button type="submit" disabled={busy || !phrase.trim()}>{busy ? '…' : 'Отправить'}</button>
</form>
{#if result}<p class="reply" class:bad={!result.ok} role="status">{result.reply}</p>{/if}

<style>
  .assistant-test { display: flex; gap: 6px; }
  input { flex: 1; min-width: 0; min-height: 40px; padding: 8px 12px; border: 1px solid var(--border, #3b3545); border-radius: 10px; background: var(--surface, #25222e); color: inherit; font: inherit; }
  button { min-height: 40px; padding: 8px 14px; border: 1px solid #8950c8; border-radius: 10px; background: var(--surface, #25222e); color: #d5afff; font: inherit; cursor: pointer; }
  button:disabled { opacity: .5; cursor: default; }
  .reply { margin: 6px 0 0; }
  .reply.bad { color: var(--danger, #e5534b); }
</style>
