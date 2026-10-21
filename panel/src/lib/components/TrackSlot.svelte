<script lang="ts">
  import MuteIcon from './MuteIcon.svelte'
  import type { TrackSlot } from '../protocol'
  import { client } from '../client.svelte'
  import { ui } from '../ui.svelte'
  import Encoder from './Encoder.svelte'
  import Fader from './Fader.svelte'
  import { design } from '../design.svelte'
  import { processKey } from '../format'

  let {
    track,
    onedit,
  }: {
    track: TrackSlot
    onedit?: (track: TrackSlot) => void
  } = $props()

  const isMetric = $derived(Boolean(track.channel?.startsWith('metric:')))
  const isApp = $derived(Boolean(track.channel?.startsWith('app:')))
  const appKey = $derived(isApp ? track.channel!.slice('app:'.length) : '')
  const app = $derived(isApp ? client.mixer?.apps.find(a => processKey(a.process) === appKey) : undefined)
  const channel = $derived(!isMetric && !isApp && track.channel ? client.channelState(track.channel) : undefined)
  const mix = $derived(client.mixer?.activeMix ?? 'creator')
  const audioLevel = $derived(!isMetric && track.channel ? client.vu[track.channel] ?? 0 : 0)

  // Трек канала следует активному миксу; трек приложения управляет громкостью самого приложения (Creator)
  const value = $derived(isApp ? app?.volume ?? 0 : channel ? (mix === 'creator' ? channel.creator : channel.audience) : 0)
  const muted = $derived(isApp ? !!app?.muted || !!client.mixer?.muteAll : channel ? (mix === 'creator' ? channel.creatorMuted : channel.audienceMuted) || !!client.mixer?.muteAll : false)
  const empty = $derived(!track.channel)
  const unavailable = $derived(!isMetric && !isApp && !!channel && !channel.available)
  const appOffline = $derived(isApp && !app)
  const noSource = $derived(isApp ? !app : !channel || unavailable)

  // Какие приложения слушаются этого канала: без них фейдер канала ничего не меняет
  const isVolumeChannel = $derived(!isMetric && !isApp && !!track.channel && track.channel !== 'mic' && track.channel !== 'linein')
  const members = $derived(isVolumeChannel ? (client.mixer?.apps ?? []).filter(a => a.channel === track.channel && !a.custom) : [])
  const membersText = $derived(members.length === 0 ? '' : members.length <= 2 ? members.map(a => a.name).join(', ') : `${members[0].name} и ещё ${members.length - 1}`)
  const emptyChannel = $derived(isVolumeChannel && members.length === 0)
  const sliderTheme = $derived(['sliders', 'studio'].includes(design.value.scheme))
  const Control = $derived(sliderTheme ? Fader : Encoder)
  const channelColors: Record<string, string> = { game: '#39d4df', chat: '#b279fa', music: '#4ee187', system: '#f4bf45', aux: '#55a9f4', mic: '#f47d77' }
  const trackColor = $derived(track.color || (sliderTheme ? channelColors[track.channel ?? ''] : '') || 'var(--accent)')

  // --- Метрики (OpenStream100 style) ---
  const metricId = $derived(isMetric ? track.channel!.slice('metric:'.length) : '')
  const rawMetricVal = $derived(isMetric ? client.metrics[metricId] : null)
  const metricHistory = $derived(isMetric && metricId ? (client.history[metricId] ?? []) : [])

  const metricData = $derived.by(() => {
    if (!isMetric) return null
    const val = rawMetricVal ?? 0
    if (rawMetricVal == null) return { pct: 0, text: '—', unit: metricId === 'cpu.temp' ? 'нужен админ' : 'нет данных', isAlert: false, isWarn: false, noData: true }
    let pct = 0
    let text = '...'
    let unit = ''

    if (metricId === 'ram.free') {
      const total = client.hardware?.ramTotalGb ?? 0
      const used = client.metrics['ram.used'] ?? 0
      const free = Math.max(0, total - used)
      pct = total > 0 ? Math.round((free / total) * 100) : 0
      text = total > 0 ? `${free.toFixed(1)}` : '...'
      unit = 'ГБ своб.'
    } else if (metricId === 'ram.used') {
      const total = client.hardware?.ramTotalGb ?? 0
      pct = total > 0 ? Math.round(((val) / total) * 100) : 0
      text = (val).toFixed(1)
      unit = 'ГБ'
    } else if (metricId.endsWith('.temp')) {
      pct = Math.min(100, Math.max(0, val))
      text = `${Math.round(val)}`
      unit = '°C'
    } else if (metricId.endsWith('.load') || metricId.includes('activity')) {
      pct = Math.min(100, Math.max(0, val))
      text = `${Math.round(val)}`
      unit = '%'
    } else if (metricId.startsWith('net.')) {
      pct = Math.min(100, Math.max(0, (val / (10 * 1024 * 1024)) * 100))
      if (val >= 1024 * 1024) { text = (val / (1024 * 1024)).toFixed(1); unit = 'МБ/с' }
      else if (val >= 1024) { text = (val / 1024).toFixed(0); unit = 'КБ/с' }
      else { text = val.toFixed(0); unit = 'Б/с' }
    } else {
      pct = Math.min(100, Math.max(0, val))
      text = `${Math.round(val)}`
    }

    const isAlert = pct >= 85
    const isWarn = pct >= 70 && !isAlert
    return { pct, text, unit, isAlert, isWarn }
  })

  // Генерация точек для мини-графика (SVG полилиния)
  const sparklinePoints = $derived.by(() => {
    if (!isMetric || metricHistory.length < 2) return ''
    const h = metricHistory
    const max = Math.max(...h, 1)
    const width = 80
    const height = 30
    return h.map((v, i) => {
      const x = (i / (h.length - 1)) * width
      const y = height - (Math.min(1, Math.max(0, v / max)) * (height - 4)) - 2
      return `${x.toFixed(1)},${y.toFixed(1)}`
    }).join(' ')
  })

  function handleEditClick(e: MouseEvent) {
    e.stopPropagation()
    onedit?.(track)
  }
</script>

<div
  class="slot-wrapper"
  class:empty
  class:unavailable
  class:is-metric={isMetric}
  class:slider-theme={sliderTheme}
  class:alert={metricData?.isAlert}
  style:--vu={trackColor}
>
  {#if empty}
    <button type="button" class="empty-btn" onclick={handleEditClick} title="Нажмите, чтобы настроить этот трек">
      <span class="plus-icon">+</span>
      <span class="empty-label">Настроить трек</span>
    </button>
  {:else if isMetric}
    <!-- OpenStream100 Style Hardware Metric Monitor Strip -->
    <div class="head">
      <span class="icon">{track.icon || '📊'}</span>
      <span class="name" title="{track.name}">{track.name}</span>
      <span class="metric-tag" class:alert={metricData?.isAlert} class:warn={metricData?.isWarn}>
        {metricData?.noData ? 'N/A' : metricData?.isAlert ? 'HOT' : (metricData?.isWarn ? 'WARN' : 'LIVE')}
      </span>
    </div>

    <div class="metric-body">
      <!-- Вертикальный цветной уровень (Gauge) -->
      <div class="vu-wrapper">
        <div class="vu" aria-hidden="true">
          <div
            class="vu-bar metric-bar"
            class:alert={metricData?.isAlert}
            class:warn={metricData?.isWarn}
            style:clip-path="inset({100 - (metricData?.pct ?? 0)}% 0 0 0)"
          ></div>
        </div>
      </div>

      <!-- Центральный цифровой блок и мини-график тренда -->
      <div class="metric-center">
        <div class="big-metric">
          <span class="big-num num">{metricData?.text ?? '...'}</span>
          {#if metricData?.unit}
            <span class="metric-unit muted">{metricData.unit}</span>
          {/if}
        </div>

        {#if sparklinePoints}
          <div class="sparkline-container" title="История значений">
            <svg viewBox="0 0 80 30" class="sparkline" preserveAspectRatio="none">
              <polyline
                fill="none"
                stroke={metricData?.isAlert ? 'var(--danger)' : trackColor}
                stroke-width="2"
                stroke-linecap="round"
                stroke-linejoin="round"
                points={sparklinePoints}
              />
            </svg>
          </div>
        {/if}

        <div class="pct-bar-bg">
          <div
            class="pct-bar-fill"
            class:alert={metricData?.isAlert}
            class:warn={metricData?.isWarn}
            style:width="{metricData?.pct ?? 0}%"
            style:background={trackColor}
          ></div>
        </div>
      </div>
    </div>

    <div class="foot">
      <span class="pct num">{metricData?.pct ?? 0}%</span>
      <button
        type="button"
        class="sys-btn"
        onclick={() => ui.setView('system')}
        title="Перейти к подробному мониторингу системы"
      >
        SYS
      </button>
    </div>
  {:else}
    <!-- Regular Audio Channel Track -->
    <div class="head">
      <span class="icon">{track.icon}</span>
      <span class="name">{track.name}</span>
    </div>
    {#if isVolumeChannel}
      <button
        type="button" class="members" class:none={emptyChannel}
        title={emptyChannel ? 'Фейдер канала управляет громкостью приложений, привязанных к нему. Сейчас таких нет: привяжите приложение на вкладке «Приложения».' : 'Приложения этого канала. Привязка меняется на вкладке «Приложения».'}
        onclick={() => ui.setView('apps')}
      >{emptyChannel ? 'нет приложений · привязать' : membersText}</button>
    {/if}

    <div class="body">
      {#if channel && !sliderTheme}
        <div class="mix-levels" aria-label="Уровни Creator и Audience">
          <div><span class="level-rail"><i style:height="{channel.creatorMuted ? 0 : channel.creator}%"></i></span><small>C</small><b>{channel.creator}%</b></div>
          <div><span class="level-rail audience"><i style:height="{channel.audienceMuted ? 0 : channel.audience}%"></i></span><small>A</small><b>{channel.audience}%</b></div>
        </div>
      {/if}
      <div class="vu" aria-hidden="true">
        <div class="vu-bar" style:clip-path="inset({100 - audioLevel}% 0 0 0)"></div>
      </div>
      <Control
        {value}
        color={trackColor}
        {muted}
        disabled={noSource}
        label="Громкость {track.name}"
        onchange={v => isApp ? client.setApp(app!.process, { volume: v }) : client.setVolume(track.channel!, mix, v)}
        onstart={() => client.beginDrag(track.channel!)}
        onend={() => client.endDrag(track.channel!)}
      />
    </div>

    <div class="foot">
      <span class="pct num">{unavailable ? 'нет' : appOffline ? 'не играет' : `${value}%`}</span>
      <button
        class="mute"
        class:on={muted}
        disabled={noSource}
        aria-pressed={muted}
        aria-label="Выключить звук {track.name}"
        onclick={() => isApp
          ? client.setApp(app!.process, { muted: !app!.muted })
          : client.setMute(track.channel!, mix, !(mix === 'creator' ? channel!.creatorMuted : channel!.audienceMuted))}
      ><MuteIcon /></button>
    </div>
  {/if}

  {#if onedit}
    <button
      type="button"
      class="edit-trigger"
      onclick={handleEditClick}
      title="Настроить трек"
      aria-label="Настроить трек"
    >
      ⚙
    </button>
  {/if}
</div>

<style>
  .slot-wrapper {
    position: relative;
    background: var(--panel); border: 1px solid var(--line); border-radius: 14px;
    padding: 10px; display: flex; flex-direction: column; gap: 8px; min-height: 240px; min-width: 0;
    transition: border-color 0.15s ease, box-shadow 0.15s ease;
  }
  .slot-wrapper:hover { border-color: var(--fg-muted); }
  .slot-wrapper.alert {
    border-color: var(--danger);
    box-shadow: 0 0 12px rgba(229, 72, 77, 0.25);
  }
  .slot-wrapper.empty { align-items: stretch; justify-content: stretch; border-style: dashed; padding: 0; }

  .empty-btn {
    width: 100%; height: 100%; min-height: 240px;
    background: transparent; border: none; cursor: pointer;
    display: flex; flex-direction: column; align-items: center; justify-content: center;
    gap: 6px; color: var(--fg-muted); border-radius: 14px;
  }
  .empty-btn:hover { color: var(--accent); }
  .plus-icon { font-size: 26px; line-height: 1; font-weight: 300; }
  .empty-label { font-size: 12px; }

  .head { display: flex; align-items: center; gap: 8px; min-width: 0; padding-right: 20px; }
  .icon { font-size: 20px; flex-shrink: 0; }
  .members { background: none; border: 0; padding: 0; margin: -2px 0 0; font: inherit; font-size: 11px; color: var(--fg-muted); text-align: left; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; cursor: pointer; }
  .members.none { color: var(--accent); }
  .name { font-weight: 500; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; flex: 1; font-size: 14px; }

  .metric-tag {
    font-size: 9px; font-weight: 700; padding: 1px 5px; border-radius: 4px;
    background: rgba(70, 194, 138, 0.2); color: var(--ok); letter-spacing: 0.5px;
  }
  .metric-tag.warn { background: rgba(245, 158, 11, 0.2); color: #f59e0b; }
  .metric-tag.alert { background: rgba(229, 72, 77, 0.2); color: var(--danger); }

  .body { flex: 1; display: flex; justify-content: center; gap: 8px; min-height: 140px; }
  .body :global(.fader) { max-width: 104px; }

  /* Metric Body (OpenStream100 Hardware Monitor) */
  .metric-body {
    flex: 1; display: flex; align-items: stretch; gap: 10px; min-height: 140px;
  }
  .vu-wrapper { display: flex; }
  .vu { width: 14px; border-radius: 6px; background: var(--well); border: 1px solid var(--line); overflow: hidden; position: relative; }
  .vu-bar {
    position: absolute; inset: 0;
    background: linear-gradient(to top, var(--ok) 0 62%, var(--accent) 62% 86%, var(--danger) 86% 100%);
    transition: clip-path 80ms ease-out;
  }
  .metric-bar {
    background: linear-gradient(to top, var(--ok) 0 60%, #f59e0b 60% 85%, var(--danger) 85% 100%);
  }
  .metric-bar.warn {
    background: linear-gradient(to top, #f59e0b 0 85%, var(--danger) 85% 100%);
  }
  .metric-bar.alert {
    background: var(--danger);
  }

  .metric-center {
    flex: 1; display: flex; flex-direction: column; justify-content: space-between;
    min-width: 0; padding: 4px 0;
  }
  .big-metric {
    display: flex; flex-direction: column; align-items: flex-start; line-height: 1;
  }
  .big-num {
    font-size: 28px; font-weight: 700; letter-spacing: -0.5px;
  }
  .metric-unit {
    font-size: 11px; margin-top: 2px;
  }

  .sparkline-container {
    width: 100%; height: 32px; margin: 4px 0;
    background: var(--well); border: 1px solid var(--line); border-radius: 6px;
    padding: 2px; overflow: hidden;
  }
  .sparkline { width: 100%; height: 100%; }

  .pct-bar-bg {
    width: 100%; height: 6px; border-radius: 3px; background: var(--well);
    border: 1px solid var(--line); overflow: hidden;
  }
  .pct-bar-fill {
    height: 100%; border-radius: 3px; transition: width 150ms ease;
  }
  .pct-bar-fill.warn { background: #f59e0b !important; }
  .pct-bar-fill.alert { background: var(--danger) !important; }

  .foot { display: flex; align-items: center; justify-content: space-between; gap: 8px; }
  .pct { font-size: 18px; font-weight: 300; }
  .num { font-variant-numeric: tabular-nums; }
  .mute { min-width: 48px; padding: 6px 10px; font-weight: 500; font-size: 13px; }
  .mute.on { background: var(--danger); border-color: var(--danger); color: #fff; }
  .unavailable { opacity: 0.6; }

  .sys-btn {
    min-width: 48px; padding: 6px 10px; font-weight: 600; font-size: 11px;
    background: var(--well); border: 1px solid var(--line); color: var(--fg-muted);
    border-radius: 6px; cursor: pointer;
  }
  .sys-btn:hover { color: var(--fg); border-color: var(--accent); }

  .edit-trigger {
    position: absolute; top: 8px; right: 8px;
    width: 22px; height: 22px; padding: 0; border-radius: 6px;
    background: rgba(15, 17, 21, 0.85); border: 1px solid var(--line);
    color: var(--fg-muted); font-size: 11px;
    display: flex; align-items: center; justify-content: center;
    opacity: 0; transition: opacity 0.15s ease, color 0.15s ease;
    z-index: 2; cursor: pointer;
  }
  .slot-wrapper:hover .edit-trigger,
  .edit-trigger:focus { opacity: 1; }
  .edit-trigger:hover { color: var(--fg); border-color: var(--accent); }
  .slot-wrapper:not(.is-metric) { background: var(--well); border-radius: 8px; padding: 14px 10px; }
  .body { flex-wrap: wrap; align-items: center; gap: 12px; }
  .body > .vu { height: 80px; width: 8px; }
  .mix-levels { display: flex; gap: 14px; justify-content: center; width: 100%; }
  .mix-levels > div { display: flex; flex-direction: column; align-items: center; gap: 3px; }
  .level-rail { position: relative; width: 16px; height: 100px; background: var(--panel-2); overflow: hidden; }
  .level-rail i { position: absolute; bottom: 0; left: 0; right: 0; background: #39c6ed; }
  .level-rail.audience i { background: #8271f9; }
  .level-rail:after { content: ''; position: absolute; inset: 0; background: repeating-linear-gradient(to top, transparent 0 5px, var(--well) 5px 7px); }
  .mix-levels small { font-size: 10px; color: var(--fg-muted); }
  .mix-levels b { font-size: 11px; font-weight: 500; font-variant-numeric: tabular-nums; }
  .foot { border-top: 1px solid var(--line); padding-top: 10px; }
  .slider-theme:not(.is-metric) { background: var(--panel); border-top: 3px solid var(--vu); padding: 18px 12px 14px; }
  .slider-theme .body { flex-wrap: nowrap; min-height: 250px; align-items: stretch; padding: 14px 10px; }
  .slider-theme .body > .vu { height: auto; width: 8px; }
  .slider-theme .body :global(.fader) { min-height: 250px; max-width: 80px; }
  .slider-theme .head { justify-content: center; }
  .slider-theme .name { text-transform: uppercase; letter-spacing: .08em; }
  .slider-theme .pct { font-size: 26px; font-weight: 300; }
  .slider-theme .mute { color: var(--vu); border-color: var(--vu); min-width: 60px; }
</style>
