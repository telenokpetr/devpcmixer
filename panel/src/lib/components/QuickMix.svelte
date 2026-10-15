<script lang="ts">
  import { client } from '../client.svelte'
  import { ui } from '../ui.svelte'
  import { design } from '../design.svelte'

  const MAX_APPS = 8

  // Основной звук: устройство вывода Windows по умолчанию; остальные устройства свёрнуты
  const outputs = $derived(client.devices.filter(d => d.flow === 'render').toSorted((a, b) => Number(b.isDefault) - Number(a.isDefault)))
  const main = $derived(outputs.find(d => d.isDefault) ?? null)
  const others = $derived(outputs.filter(d => !d.isDefault))

  const mic = $derived(client.channelState('mic'))
  const system = $derived(client.channelState('system'))

  // Приложения: играющие первыми (порядок задаёт агент)
  const apps = $derived((client.mixer?.apps ?? []).filter(a => a.process.toLowerCase() !== 'systemsounds'))
  const shown = $derived(apps.slice(0, MAX_APPS))

  const pct = (v: number) => Math.round(v * 100)
</script>

<section class="quick" aria-label="Основной звук, микрофон и приложения">
  {#if design.value.showQuickMix}
  <div class="cards">
    {#if main}
      <div class="card main">
        <div class="title">Основной звук <span class="sub" title={main.name}>{main.name}</span></div>
        <div class="row">
          <button type="button" class="mute" class:on={main.muted} aria-pressed={main.muted} aria-label="Выключить основной звук"
            onclick={() => client.setDeviceVolume(main.id, pct(main.volume), !main.muted)}>M</button>
          <input type="range" min="0" max="100" value={pct(main.volume)} aria-label="Громкость основного звука"
            oninput={e => client.setDeviceVolume(main.id, Number((e.target as HTMLInputElement).value))} />
          <span class="vol num">{pct(main.volume)}%</span>
        </div>
      </div>
    {/if}

    {#if mic}
      <div class="card">
        <div class="title">🎙️ Микрофон {#if !mic.available}<span class="sub">не найден</span>{/if}</div>
        <div class="row">
          <button type="button" class="mute" class:on={mic.creatorMuted} aria-pressed={mic.creatorMuted} aria-label="Выключить микрофон" disabled={!mic.available}
            onclick={() => client.setMute('mic', 'creator', !mic.creatorMuted)}>M</button>
          <input type="range" min="0" max="100" value={mic.creator} aria-label="Громкость микрофона" disabled={!mic.available}
            oninput={e => client.setVolume('mic', 'creator', Number((e.target as HTMLInputElement).value))} />
          <span class="vol num">{Math.round(mic.creator)}%</span>
        </div>
      </div>
    {/if}

    {#if system}
      <div class="card">
        <div class="title">🔔 Системные звуки <span class="sub">уведомления Windows</span></div>
        <div class="row">
          <button type="button" class="mute" class:on={system.creatorMuted} aria-pressed={system.creatorMuted} aria-label="Выключить системные звуки"
            onclick={() => client.setMute('system', 'creator', !system.creatorMuted)}>M</button>
          <input type="range" min="0" max="100" value={system.creator} aria-label="Громкость системных звуков"
            oninput={e => client.setVolume('system', 'creator', Number((e.target as HTMLInputElement).value))} />
          <span class="vol num">{Math.round(system.creator)}%</span>
        </div>
      </div>
    {/if}
  </div>
  {/if}

  {#if design.value.showApps && shown.length > 0}
    <div class="apps-head">
      <span class="label">Приложения</span>
      <button type="button" class="link" onclick={() => ui.setView('apps')}>
        {apps.length > shown.length ? `Все (${apps.length}) и каналы` : 'Каналы приложений'}
      </button>
    </div>
    <div class="cards">
      {#each shown as a (a.process)}
        <div class="card" class:idle={!a.active}>
          <div class="title"><span class="app-name" title={a.process}>{a.name}</span>{#if a.custom}<span class="sub">своя</span>{/if}</div>
          <div class="row">
            <button type="button" class="mute" class:on={a.muted} aria-pressed={a.muted} aria-label="Выключить звук {a.name}"
              onclick={() => client.setApp(a.process, { muted: !a.muted })}>M</button>
            <input type="range" min="0" max="100" value={a.volume} aria-label="Громкость {a.name}"
              oninput={e => client.setApp(a.process, { volume: Number((e.target as HTMLInputElement).value) })} />
            <span class="vol num">{a.volume}%</span>
          </div>
        </div>
      {/each}
    </div>
  {/if}

  {#if design.value.showDevices && others.length > 0}
    <details class="others">
      <summary>Другие устройства вывода ({others.length})</summary>
      <div class="cards">
        {#each others as d (d.id)}
          <div class="card">
            <div class="title"><span class="app-name" title={d.name}>{d.name}</span>{#if d.id === client.audienceDeviceId}<span class="sub">Audience</span>{/if}</div>
            <div class="row">
              <button type="button" class="mute" class:on={d.muted} aria-pressed={d.muted} aria-label="Выключить звук {d.name}"
                onclick={() => client.setDeviceVolume(d.id, pct(d.volume), !d.muted)}>M</button>
              <input type="range" min="0" max="100" value={pct(d.volume)} aria-label="Громкость {d.name}"
                oninput={e => client.setDeviceVolume(d.id, Number((e.target as HTMLInputElement).value))} />
              <span class="vol num">{pct(d.volume)}%</span>
              <button type="button" class="make-main" title="Сделать основным устройством вывода" onclick={() => client.setDefaultDevice(d.id)}>Основным</button>
            </div>
          </div>
        {/each}
      </div>
    </details>
  {/if}
</section>

<style>
  .quick { display: flex; flex-direction: column; gap: 10px; padding: 0 16px 10px; }
  .cards { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 10px; }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 8px 12px; display: flex; flex-direction: column; gap: 4px; min-width: 0; }
  .card.main { border-color: var(--accent); }
  .card.idle { opacity: 0.7; }
  .title { display: flex; align-items: baseline; gap: 8px; min-width: 0; font-size: 13px; font-weight: 600; }
  .sub { font-size: 11px; font-weight: 400; color: var(--fg-muted); overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; }
  .app-name { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }
  .row { display: flex; align-items: center; gap: 10px; }
  .row input[type='range'] { flex: 1; min-width: 70px; height: 32px; accent-color: var(--accent); }
  .vol { min-width: 3.2em; text-align: right; font-size: 14px; font-weight: 500; }
  .num { font-variant-numeric: tabular-nums; }
  .mute, .make-main { height: 36px; border-radius: 10px; border: 1px solid var(--line); background: var(--well); color: var(--fg); cursor: pointer; }
  .mute { min-width: 36px; font-weight: 700; }
  .mute.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .mute:disabled { opacity: 0.4; cursor: default; }
  .make-main { padding: 0 10px; font-size: 12px; white-space: nowrap; }
  .apps-head { display: flex; align-items: center; justify-content: space-between; }
  .label { font-size: 12px; text-transform: uppercase; letter-spacing: 0.05em; color: var(--fg-muted); }
  .link { background: none; border: 0; color: var(--accent); cursor: pointer; font-size: 13px; }
  .others summary { cursor: pointer; font-size: 13px; color: var(--fg-muted); padding: 4px 0 8px; }
</style>
