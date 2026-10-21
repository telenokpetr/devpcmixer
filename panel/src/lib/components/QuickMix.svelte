<script lang="ts">
  import { onDestroy } from 'svelte'
  import MuteIcon from './MuteIcon.svelte'
  import AnalogMeter from './AnalogMeter.svelte'
  import { client } from '../client.svelte'
  import { ui } from '../ui.svelte'
  import { design } from '../design.svelte'
  import { faderRange } from '../faderRange'

  const MAX_APPS = 8
  const mainMarks = Array.from({ length: 21 }, (_, i) => i * 5)
  const mainLabels = [0, 25, 50, 75, 100]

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
  let mainDragId: string | null = null
  function endMainDrag() {
    if (mainDragId) client.endDrag(`device:${mainDragId}`)
    mainDragId = null
  }
  function beginMainDrag() {
    endMainDrag()
    if (main) { mainDragId = main.id; client.beginDrag(`device:${main.id}`) }
  }
  onDestroy(endMainDrag)
</script>

<svelte:window onpointerup={endMainDrag} onpointercancel={endMainDrag} onblur={endMainDrag} />

<section class="quick" aria-label="Основной звук, микрофон и приложения">
  <div class="overview">
  <div class="master-column">
  <AnalogMeter level={client.vu.master ?? null} source="Main" />
    {#if main}
      <div class="card main">
        <div class="title" title="Основной вывод Windows: громкость синхронизируется с устройством"><span>MAIN</span> <button type="button" class="output-settings" aria-label="Выбрать основной вывод ПК" onclick={() => ui.openSettings('audio')}>⚙</button></div>
        <div class="row">
          <div class="main-fader">
          <input use:faderRange={pct(main.volume)} type="range" min="0" max="100" value={pct(main.volume)} disabled={main.volumeAvailable === false} aria-label="Громкость основного звука"
            onpointerdown={beginMainDrag}
            oninput={e => client.setDeviceVolume(main.id, Number((e.target as HTMLInputElement).value))} />
            <div class="main-fader-scale" aria-hidden="true">
              {#each mainMarks as mark}<i class:major={mark % 25 === 0} style:left={`${mark}%`}></i>{/each}
              {#each mainLabels as mark}<span style:left={`${mark}%`}>{mark}</span>{/each}
            </div>
          </div>
          <button type="button" class="mute" class:on={main.muted} disabled={main.volumeAvailable === false} aria-pressed={main.muted} aria-label={main.muted ? 'Включить основной звук' : 'Выключить основной звук'}
            onclick={() => client.setDeviceVolume(main.id, pct(main.volume), !main.muted)}><MuteIcon /></button>
        </div>
      </div>
      {#if main.volumeAvailable === false}<span class="sub">Нет связи с усилителем</span>{/if}
    {/if}
  </div>
  {#if design.value.showQuickMix}
  <div class="cards">

    {#if mic}
      <div class="card">
        <div class="title">🎙️ Микрофон {#if !mic.available}<span class="sub">не найден</span>{/if}</div>
        <div class="row">
          <button type="button" class="mute" class:on={mic.creatorMuted} aria-pressed={mic.creatorMuted} aria-label="Выключить микрофон" disabled={!mic.available}
            onclick={() => client.setMute('mic', 'creator', !mic.creatorMuted)}><MuteIcon /></button>
          <input use:faderRange={mic.creator} type="range" min="0" max="100" value={mic.creator} aria-label="Громкость микрофона" disabled={!mic.available}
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
            onclick={() => client.setMute('system', 'creator', !system.creatorMuted)}><MuteIcon /></button>
          <input use:faderRange={system.creator} type="range" min="0" max="100" value={system.creator} aria-label="Громкость системных звуков"
            oninput={e => client.setVolume('system', 'creator', Number((e.target as HTMLInputElement).value))} />
          <span class="vol num">{Math.round(system.creator)}%</span>
        </div>
      </div>
    {/if}
  </div>
  {/if}
  </div>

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
              onclick={() => client.setApp(a.process, { muted: !a.muted })}><MuteIcon /></button>
            <input use:faderRange={a.volume} type="range" min="0" max="100" value={a.volume} aria-label="Громкость {a.name}"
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
                onclick={() => client.setDeviceVolume(d.id, pct(d.volume), !d.muted)}><MuteIcon /></button>
              <input use:faderRange={pct(d.volume)} type="range" min="0" max="100" value={pct(d.volume)} aria-label="Громкость {d.name}"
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
  .overview { display: grid; grid-template-columns: minmax(240px, 340px) minmax(0, 1fr); gap: 14px; align-items: start; }
  .master-column { display: flex; flex-direction: column; gap: 8px; min-width: 0; }
  .main .title { justify-content: space-between; }
  .main .title > span { color: #f0525c; font-size: 21px; font-weight: 800; letter-spacing: 1.5px; line-height: 28px; }
  .output-settings { min-width: 32px; min-height: 28px; border: 0; padding: 0; background: transparent; color: var(--fg-muted); cursor: pointer; font-size: 20px; }
  .main .row { gap: 14px; }
  .main .main-fader { position: relative; flex: 1; min-width: 0; height: 84px; }
  .main .row input[type='range'] { display: block; width: 100%; min-width: 0; height: 60px; margin: 0; appearance: none; background: transparent; cursor: pointer; }
  .main input[type='range']::-webkit-slider-runnable-track { height: 12px; border-radius: 6px; background: linear-gradient(#c9c9d0, #fafafd 40%, #eeeef2 65%, #d4d4dd); border: 1px solid #f8f8fc; box-shadow: 0 1px 0 #ffffff1f; }
  .main input[type='range']::-webkit-slider-thumb { appearance: none; width: 44px; height: 38px; margin-top: -14px; border-radius: 5px; background: linear-gradient(90deg, transparent 46%, #fff7f1 47%, #fff7f1 52%, transparent 53%), linear-gradient(110deg, #ff9c9e 0%, #f35e66 12%, #c82b3c 23%, #e84a56 40%, #d63544 75%, #941d2c 100%); border: 1px solid #ff848b; border-bottom: 3px solid #771a28; border-right: 3px solid #a01f2d; box-shadow: inset 2px 2px 1px #ffffff73, inset -2px -2px 2px #48040d59, 0 3px 2px #000a, 0 6px 7px #0005; }
  .main input[type='range']::-moz-range-track { height: 12px; border-radius: 6px; background: linear-gradient(#c9c9d0, #fafafd 40%, #eeeef2 65%, #d4d4dd); border: 1px solid #f8f8fc; }
  .main input[type='range']::-moz-range-progress { background: transparent; }
  .main input[type='range']::-moz-range-thumb { box-sizing: border-box; width: 44px; height: 38px; border-radius: 5px; background: linear-gradient(90deg, transparent 46%, #fff7f1 47%, #fff7f1 52%, transparent 53%), linear-gradient(110deg, #ff9c9e, #d63544 75%, #941d2c); border: 1px solid #ff848b; border-bottom: 3px solid #771a28; border-right: 3px solid #a01f2d; box-shadow: inset 2px 2px 1px #ffffff73, 0 3px 2px #000a; }
  .main-fader-scale { position: absolute; top: 52px; left: 22px; right: 22px; height: 32px; pointer-events: none; }
  .main-fader-scale i { position: absolute; top: 0; height: 7px; width: 1.5px; margin-left: -.75px; background: #fffc; }
  .main-fader-scale i.major { height: 12px; width: 2.5px; margin-left: -1.25px; background: #fff; }
  .main-fader-scale span { position: absolute; top: 14px; margin-left: -14px; width: 28px; text-align: center; color: #fff; font: 600 11px Helvetica, Arial, sans-serif; }
  .main .mute { flex: 0 0 64px; width: 64px; min-width: 64px; height: 64px; min-height: 64px; margin-top: -24px; border-radius: 12px; padding: 14px; }
  .main .mute :global(svg) { display: block; width: 32px; height: 32px; margin: auto; }
  .overview .cards { grid-template-columns: repeat(auto-fit, minmax(240px, 1fr)); }
  @media (max-width: 720px) { .overview { grid-template-columns: minmax(0, 1fr); } }
  .quick { display: flex; flex-direction: column; gap: 10px; }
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
