<script lang="ts">
  import MuteIcon from './MuteIcon.svelte'
  import { client } from '../client.svelte'
  import { faderRange } from '../faderRange'

  const mixer = $derived(client.mixer)
  const apps = $derived(mixer?.apps ?? [])
  // К микрофону приложения не привязываются: он входной, а не выходной канал.
  import { processKey } from '../format'
  const outputs = $derived(client.devices.filter(d => d.flow === 'render'))
  const choices = $derived((client.snapshot?.channels ?? []).filter(c => c.kind === 'playback'))
</script>

<section class="apps">
  <p class="intro muted">
    У каждого приложения своя громкость и mute. Приложение относится к одному каналу: фейдер канала на экране «Микшер»
    управляет всеми приложениями, у которых нет своих настроек. Пометка «своя» значит, что приложение фейдер не слушается.
  </p>

  {#if apps.length === 0}
    <p class="empty muted">Нет приложений со звуком на устройстве вывода по умолчанию. Запустите что-нибудь со звуком.</p>
  {:else}
    <ul>
      {#each apps as a (a.process)}
        <li class:idle={!a.active}>
          <div class="who">
            <span class="name">{a.name}</span>
            <span class="muted proc">{a.process}{a.active ? '' : ' · не играет'}{a.custom ? ' · своя громкость' : ''}</span>
          </div>
          <div class="ctl">
            <input
              use:faderRange={a.volume}
              type="range" min="0" max="100" step="1"
              value={a.volume}
              aria-label="Громкость {a.name}"
              oninput={e => client.setApp(a.process, { volume: Number((e.target as HTMLInputElement).value) })}
            />
            <span class="vol num">{a.volume}%</span>
            <button
              type="button" class="mute" class:on={a.muted}
              aria-label={a.muted ? 'Включить звук' : 'Выключить звук'}
              aria-pressed={a.muted}
              onclick={() => client.setApp(a.process, { muted: !a.muted })}
            ><MuteIcon /></button>
            {#if a.custom}
              <button type="button" class="reset" title="Снова слушаться канала" onclick={() => client.setApp(a.process, { reset: true })}>↺</button>
            {/if}
          </div>
          <select
            value={a.channel}
            aria-label="Канал для {a.name}"
            onchange={e => client.assignApp(a.process, (e.target as HTMLSelectElement).value)}
          >
            {#each choices as c}<option value={c.id}>{c.name}</option>{/each}
          </select>

          <details class="routing"><summary>Вывод звука и монитор</summary><div class="routing-fields">
            <label>
              <span class="muted">Вывод звука</span>
              <select
                value={a.output ?? ''}
                disabled={!mixer?.canRouteApps}
                title={mixer?.canRouteApps ? 'Устройство, на которое приложение выводит звук' : 'Эта версия Windows не позволяет назначать устройство приложению'}
                aria-label="Устройство вывода для {a.name}"
                onchange={e => client.setAppOutput(a.process, (e.target as HTMLSelectElement).value || null)}
              >
                <option value="">По умолчанию{mixer?.device ? ` (${mixer.device})` : ''}</option>
                {#each outputs as d}<option value={d.id}>{d.name}</option>{/each}
              </select>
            </label>
            <label>
              <span class="muted">Монитор</span>
              <select
                value={client.appMonitors[processKey(a.process)] ?? ''}
                title="Окна приложения переносятся на этот монитор, в том числе новые"
                aria-label="Монитор для {a.name}"
                onchange={e => client.setAppMonitor(a.process, (e.target as HTMLSelectElement).value || null)}
              >
                <option value="">Не привязан</option>
                {#each client.monitors.filter(m => m.width) as m}<option value={m.id}>{m.name}</option>{/each}
              </select>
            </label>
            <label class="check" title="Пока окно этого приложения активно, мышь не выйдет за границы его монитора. Когда вы переключитесь на другое окно, замок снимется.">
              <input
                type="checkbox"
                checked={client.appMouseLock.includes(processKey(a.process))}
                onchange={e => client.setAppMouseLock(a.process, (e.target as HTMLInputElement).checked)}
              />
              <span>🔒 Запирать мышь на его мониторе, пока оно активно</span>
            </label>
          </div></details>
        </li>
      {/each}
    </ul>
  {/if}

  <p class="foot muted">Показаны приложения со всех устройств вывода. Основное устройство{mixer?.device ? ` (${mixer.device})` : ''} переключается на экране «Микшер»: «Другие устройства вывода» → «Основным».</p>
</section>

<style>
  .apps { padding: 12px 16px 24px; display: flex; flex-direction: column; gap: 12px; max-width: 860px; width: 100%; margin: 0 auto; }
  .intro, .foot { font-size: 14px; line-height: 1.4; }
  .empty { padding: 24px 0; text-align: center; }
  ul { list-style: none; margin: 0; padding: 0; display: flex; flex-direction: column; gap: 8px; }
  li {
    display: grid; grid-template-columns: minmax(120px, 1fr) minmax(200px, 1.4fr) 140px; align-items: center; gap: 12px;
    background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 10px 14px;
  }
  li.idle { opacity: 0.7; }
  .routing { grid-column: 1 / -1; }
  .routing summary { cursor: pointer; color: var(--fg-muted); font-size: 12px; padding: 4px 0; }
  .routing-fields { display: flex; flex-wrap: wrap; gap: 12px; padding-top: 10px; }
  .routing .check { flex-direction: row; align-items: center; gap: 8px; font-size: 13px; flex: 1 1 100%; }
  .routing label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; flex: 1 1 220px; min-width: 0; }
  .who { display: flex; flex-direction: column; min-width: 0; }
  .name { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .proc { font-size: 12px; }
  .ctl { display: flex; align-items: center; gap: 10px; min-width: 0; }
  .ctl input[type='range'] { flex: 1; min-width: 80px; height: 32px; accent-color: var(--accent); }
  .vol { font-size: 15px; font-weight: 500; min-width: 3.2em; text-align: right; }
  .num { font-variant-numeric: tabular-nums; }
  .mute, .reset {
    min-width: 40px; height: 40px; border-radius: 10px; border: 1px solid var(--line);
    background: var(--panel-2, #11141b); color: var(--fg); font-weight: 700; cursor: pointer;
  }
  .mute.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  @media (max-width: 720px) {
    li { grid-template-columns: 1fr 120px; }
    .ctl { grid-column: 1 / -1; order: 3; }
  }
</style>
