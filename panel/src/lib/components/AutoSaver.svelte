<script lang="ts">
  import { onMount } from 'svelte'
  import { ui } from '../ui.svelte'
  import { client } from '../client.svelte'
  import { saverPreferences } from '../saverPreferences.svelte'
  type Controller = { wake(): void; isActive(): boolean; destroy(): void }
  let mounted = $state(false), controller: Controller | undefined
  onMount(() => { mounted=true; return () => controller?.destroy() })
  $effect(() => {
    const delay=saverPreferences.value.delaySeconds, automatic=saverPreferences.value.automatic
    if (!mounted) return
    controller?.destroy()
    controller=window.DeckPanelIdle?.create({ timeout:delay*1000, enabled:()=>automatic && client.status==='online' && ui.view!=='settings' && !ui.saverActive,
      ignore:()=>ui.saverActive, show:()=>{ui.saverActive=true}, hide:()=>{ui.saverActive=false} })
    return () => controller?.destroy()
  })
  $effect(() => { if (!ui.saverActive && controller?.isActive()) controller.wake() })
</script>
