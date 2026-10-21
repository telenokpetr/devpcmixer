<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from './lib/client.svelte'
  import ConnectScreen from './lib/components/ConnectScreen.svelte'
  import PairScreen from './lib/components/PairScreen.svelte'
  import Deck from './lib/components/Deck.svelte'
  import IdleClock from './lib/components/IdleClock.svelte'
  import AutoSaver from './lib/components/AutoSaver.svelte'
  import ThemeBackdrop from './lib/components/ThemeBackdrop.svelte'
  import { ui } from './lib/ui.svelte'
  import { spokenClock } from './lib/spokenClock.svelte'
  import { deviceRadio } from './lib/radio.svelte'

  onMount(() => {
    const stopRadio = deviceRadio.mount()
    const stopVoice = spokenClock.mount()
    client.connect()
    return () => { stopRadio(); stopVoice(); client.disconnect() }
  })
  $effect(() => { spokenClock.setWeather(client.weather) })
  $effect(() => { deviceRadio.setSpeaking(spokenClock.state.speaking) })
</script>

<ThemeBackdrop />
<main class="app" class:online={client.status === 'online' && !!client.snapshot} class:saver-active={ui.saverActive} inert={ui.saverActive} aria-hidden={ui.saverActive}>
  {#if client.status === 'online' && client.snapshot}
    <Deck />
  {:else if client.status === 'pairing'}
    <PairScreen />
  {:else}
    <ConnectScreen />
  {/if}
</main>
{#if client.snapshot}<IdleClock />{/if}
<AutoSaver />

<style>
  .app {
    min-height: 100dvh;
    display: flex;
    flex-direction: column;
  }
  .app.saver-active { visibility: hidden; }
</style>
