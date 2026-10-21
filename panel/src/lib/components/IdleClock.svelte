<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from '../client.svelte'
  import { ui } from '../ui.svelte'
  import { spokenClock } from '../spokenClock.svelte'
  import { deviceRadio } from '../radio.svelte'
  import { saverPreferences } from '../saverPreferences.svelte'
  import { design } from '../design.svelte'
  import SteampunkSaver from './SteampunkSaver.svelte'

  let frame = $state<HTMLIFrameElement>()
  let ready = $state(false)
  let previousFocus: HTMLElement | null = null

  onMount(() => {
    function message(event: MessageEvent) {
      if (event.origin !== location.origin || event.source !== frame?.contentWindow) return
      if (event.data?.type === 'deckpanel:saver-ready') ready = true
      if (event.data?.type === 'deckpanel:internet-check' && client.status==='online') client.checkInternet()
      if (event.data?.type === 'deckpanel:saver-unlock') ui.saverActive = false
      if (event.data?.type === 'deckpanel:settings-open' && ['radio', 'audio', 'general'].includes(event.data.section)) {
        ui.saverActive = false; ui.openSettings(event.data.section === 'general' ? 'clock' : event.data.section)
      }
      if (event.data?.type === 'deckpanel:saver-dismiss' && !saverPreferences.value.locked) ui.saverActive = false
      if (event.data?.type === 'deckpanel:voice-toggle') spokenClock.toggle()
      if (event.data?.type === 'deckpanel:voice-preview') spokenClock.preview()
      if (event.data?.type === 'deckpanel:main-default' && client.status === 'online') {
        const device = client.devices.find(d => d.id === event.data.deviceId && d.flow === 'render')
        if (device) client.setDefaultDevice(device.id)
      }
      if (event.data?.type === 'deckpanel:main-volume' && client.status === 'online') {
        const main = client.defaultDevice, data = event.data
        if (!main || data.deviceId !== main.id) return
        if (data.value !== undefined && (typeof data.value !== 'number' || !Number.isFinite(data.value))) return
        if (data.muted !== undefined && typeof data.muted !== 'boolean') return
        client.setDeviceVolume(main.id, data.value ?? Math.round(main.volume * 100), data.muted)
      }
    }
    window.addEventListener('message', message)
    return () => { ui.saverActive = false; window.removeEventListener('message', message) }
  })

  $effect(() => {
    if (!ui.saverActive) return
    previousFocus = document.activeElement as HTMLElement | null
    ready = false
    const vu = client.watchVu(), metrics = client.watchMetrics()
    return () => {
      vu(); metrics()
      setTimeout(() => { if (previousFocus?.isConnected) previousFocus.focus({ preventScroll: true }) }, 0)
    }
  })

  $effect(() => {
    if (!ui.saverActive || !ready || !frame?.contentWindow) return
    frame.contentWindow.postMessage({
      type: 'deckpanel:saver-state',
      metrics: client.status === 'online' ? client.metrics : {},
      weather: client.weather,
      voice: { ...spokenClock.state },
      radio: { ...deviceRadio.state, schedule: { ...deviceRadio.state.schedule } },
      internet: client.internet,
      master: client.status === 'online' ? client.vu.master ?? null : null,
      devices: client.status === 'online' ? client.devices : [],
    }, location.origin)
  })
</script>

{#if ui.saverActive && design.value.saverStyle === 'steampunk'}
  <SteampunkSaver />
{:else if ui.saverActive}
  <iframe bind:this={frame} class="idle-clock" title="Часы и погода" src={`/lite.html?embeddedSaver=1&lockedSaver=${saverPreferences.value.locked ? 1 : 0}&ui=19`} onload={() => (ready = true)}></iframe>
{/if}

<style>
  .idle-clock { position: fixed; inset: 0; width: 100%; height: 100%; border: 0; z-index: 10000; background: #000; }
</style>
