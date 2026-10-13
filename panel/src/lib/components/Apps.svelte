<script lang="ts">
  import { client } from '../client.svelte'

  const mixer = $derived(client.mixer)
  const apps = $derived(mixer?.apps ?? [])
  // К микрофону приложения не привязываются: он входной, а не выходной канал.
  const choices = $derived((client.snapshot?.channels ?? []).filter(c => c.kind === 'playback'))
</script>

<section class="apps">
  <p class="intro muted">
    Каждое приложение со звуком относится к одному каналу. Фейдер канала на экране «Микшер» задаёт громкость
    всех его приложений. Пока фейдер канала не тронут, приложения остаются на своей громкости.
  </p>

  {#if apps.length === 0}
    <p class="empty muted">Нет приложений со звуком на устройстве вывода по умолчанию. Запустите что-нибудь со звуком.</p>
  {:else}
    <ul>
      {#each apps as a (a.process)}
        <li class:idle={!a.active}>
          <div class="who">
            <span class="name">{a.name}</span>
            <span class="muted proc">{a.process}{a.active ? '' : ' · не играет'}</span>
          </div>
          <span class="vol num" class:off={a.muted}>{a.muted ? 'без звука' : `${a.volume}%`}</span>
          <select
            value={a.channel}
            aria-label="Канал для {a.name}"
            onchange={e => client.assignApp(a.process, (e.target as HTMLSelectElement).value)}
          >
            {#each choices as c}<option value={c.id}>{c.name}</option>{/each}
          </select>
        </li>
      {/each}
    </ul>
  {/if}

  <p class="foot muted">Показаны приложения на устройстве вывода по умолчанию{mixer?.device ? `: ${mixer.device}` : ''}.</p>
</section>

<style>
  .apps { padding: 12px 16px 24px; display: flex; flex-direction: column; gap: 12px; max-width: 760px; width: 100%; margin: 0 auto; }
  .intro, .foot { font-size: 14px; line-height: 1.4; }
  .empty { padding: 24px 0; text-align: center; }
  ul { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 8px; }
  li {
    display: grid; grid-template-columns: 1fr auto 150px; align-items: center; gap: 12px;
    background: var(--panel); border: 1px solid var(--line); border-radius: 12px; padding: 10px 14px;
  }
  li.idle { opacity: 0.6; }
  .who { display: flex; flex-direction: column; min-width: 0; }
  .name { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .proc { font-size: 12px; }
  .vol { font-size: 15px; font-weight: 500; }
  .vol.off { color: var(--danger); }
  .num { font-variant-numeric: tabular-nums; }
  @media (max-width: 520px) { li { grid-template-columns: 1fr 110px; } .vol { display: none; } }
</style>
