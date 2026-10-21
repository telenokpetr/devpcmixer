<script lang="ts">
  import { onDestroy } from 'svelte'
  let { value, muted = false, disabled = false, color = 'var(--accent)', label = '', onchange, onstart, onend }: {
    value: number; muted?: boolean; disabled?: boolean; color?: string; label?: string;
    onchange: (value: number) => void; onstart?: () => void; onend?: () => void;
  } = $props()
  let pointer: number | null = null
  let originY = 0, originValue = 0
  let active = $state(false)
  onDestroy(() => { if (pointer !== null) { pointer = null; onend?.() } })
  function down(e: PointerEvent) {
    if (disabled || pointer !== null || (e.pointerType === 'mouse' && e.button !== 0)) return
    e.preventDefault()
    pointer = e.pointerId; originY = e.clientY; originValue = value; active = true
    ;(e.currentTarget as HTMLElement).setPointerCapture(e.pointerId)
    onstart?.()
  }
  function move(e: PointerEvent) {
    if (pointer !== e.pointerId) return
    const next = Math.max(0, Math.min(100, originValue + (originY - e.clientY) / 1.5))
    // Re-anchor at limits so reversing direction responds immediately.
    originValue = next; originY = e.clientY
    onchange(Math.round(next))
  }
  function end(e: PointerEvent) {
    if (pointer !== e.pointerId) return
    pointer = null; active = false
    const target = e.currentTarget as HTMLElement
    if (target.hasPointerCapture(e.pointerId)) target.releasePointerCapture(e.pointerId)
    onend?.()
  }
  function key(e: KeyboardEvent) {
    if (disabled) return
    const delta = e.shiftKey ? 10 : 2
    const next = e.key === 'Home' ? 0 : e.key === 'End' ? 100 :
      ['ArrowUp', 'ArrowRight'].includes(e.key) ? value + delta :
      ['ArrowDown', 'ArrowLeft'].includes(e.key) ? value - delta : null
    if (next === null) return
    e.preventDefault(); onchange(Math.max(0, Math.min(100, next)))
  }
</script>

<div class="encoder" class:active class:muted class:disabled role="slider" tabindex={disabled ? -1 : 0}
  aria-label={label} aria-valuemin="0" aria-valuemax="100" aria-valuenow={value} aria-disabled={disabled}
  aria-orientation="vertical" onpointerdown={down} onpointermove={move} onpointerup={end}
  onpointercancel={end} onlostpointercapture={end} onkeydown={key} style:--dial={color}>
  <svg viewBox="0 0 100 100" aria-hidden="true">
    <circle class="ring" cx="50" cy="50" r="42" pathLength="100" />
    <circle class="level" cx="50" cy="50" r="42" pathLength="100" stroke-dasharray="{Math.max(0, Math.min(100, value)) * .75} 100" />
  </svg>
  <span class="cap" style:transform="rotate({-135 + value * 2.7}deg)"><span></span></span>
</div>

<style>
  .encoder { width: 90px; height: 90px; position: relative; flex-shrink: 0; touch-action: none; cursor: ns-resize; border-radius: 50%; }
  svg { width: 100%; height: 100%; transform: rotate(135deg); }
  circle { fill: none; stroke-width: 4; stroke-linecap: round; }
  .ring { stroke: var(--line); stroke-dasharray: 75 100; }
  .level { stroke: var(--dial); }
  .cap { position: absolute; inset: 16%; border: 1px solid var(--line); border-radius: 50%; background: var(--panel-2); box-shadow: 0 4px 8px #0005; }
  .cap span { position: absolute; width: 3px; height: 12px; top: 6px; left: calc(50% - 1.5px); background: var(--fg); border-radius: 2px; }
  .active .cap { border-color: var(--dial); }
  .muted .level { stroke: var(--danger); }
  .disabled { opacity: .35; cursor: default; }
</style>
