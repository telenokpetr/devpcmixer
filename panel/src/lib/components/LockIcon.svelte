<script lang="ts">
  let { locked = false }: { locked?: boolean } = $props()
</script>

<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
  <rect x="5" y="10" width="14" height="11" rx="2" />
  <path d="M8 10V7a4 4 0 0 1 8 0v3M12 14v3" />
  {#if !locked}<path d="m3 3 18 18" />{/if}
</svg>

<style>svg { display: block; flex-shrink: 0; }</style>
