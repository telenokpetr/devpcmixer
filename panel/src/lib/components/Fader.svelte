<script lang="ts">
  /**
   * Вертикальный фейдер для пальца и мыши. Значение 0..100. Тянуть можно в любом месте дорожки:
   * положение пальца сразу становится значением, как на аппаратном микшере с сенсорным слайдером.
   */
  let {
    value,
    color = 'var(--accent)',
    muted = false,
    disabled = false,
    label = '',
    onchange,
    onstart,
    onend,
  }: {
    value: number
    color?: string
    muted?: boolean
    disabled?: boolean
    label?: string
    onchange: (v: number) => void
    onstart?: () => void
    onend?: () => void
  } = $props()

  let track: HTMLDivElement | undefined = $state()
  let active = $state(false)

  function valueAt(clientY: number): number {
    if (!track) return value
    const r = track.getBoundingClientRect()
    const frac = 1 - (clientY - r.top) / Math.max(1, r.height)
    return Math.round(Math.min(1, Math.max(0, frac)) * 100)
  }

  function down(e: PointerEvent) {
    if (disabled) return
    active = true
    track?.setPointerCapture(e.pointerId)
    onstart?.()
    onchange(valueAt(e.clientY))
  }

  function move(e: PointerEvent) {
    if (active) onchange(valueAt(e.clientY))
  }

  function up(e: PointerEvent) {
    if (!active) return
    active = false
    if (track?.hasPointerCapture(e.pointerId)) track.releasePointerCapture(e.pointerId)
    onend?.()
  }

  function key(e: KeyboardEvent) {
    if (disabled) return
    const step = e.shiftKey ? 10 : 2
    let next: number | null = null
    if (e.key === 'ArrowUp' || e.key === 'ArrowRight') next = value + step
    else if (e.key === 'ArrowDown' || e.key === 'ArrowLeft') next = value - step
    else if (e.key === 'Home') next = 0
    else if (e.key === 'End') next = 100
    if (next === null) return
    e.preventDefault()
    onchange(Math.min(100, Math.max(0, next)))
  }
</script>

<div
  class="fader"
  class:active
  class:muted
  class:disabled
  bind:this={track}
  role="slider"
  tabindex={disabled ? -1 : 0}
  aria-label={label}
  aria-orientation="vertical"
  aria-valuemin="0"
  aria-valuemax="100"
  aria-valuenow={value}
  aria-disabled={disabled}
  onpointerdown={down}
  onpointermove={move}
  onpointerup={up}
  onpointercancel={up}
  onkeydown={key}
  style:--c={color}
>
  <div class="fill" style:height="{value}%"></div>
  <div class="thumb" style:bottom="calc({value}% - 3px)"></div>
</div>

<style>
  .fader {
    position: relative; flex: 1; min-width: 44px; border-radius: 10px; background: var(--well);
    border: 1px solid var(--line); touch-action: none; cursor: ns-resize; overflow: hidden; outline: none;
  }
  .fader:focus-visible { box-shadow: 0 0 0 2px var(--accent); }
  .fader.disabled { opacity: 0.35; cursor: not-allowed; }
  .fill { position: absolute; left: 0; right: 0; bottom: 0; background: var(--c); opacity: 0.28; transition: height 60ms linear; }
  .fader.active .fill { transition: none; }
  .fader.muted .fill { background: var(--danger); opacity: 0.25; }
  .thumb { position: absolute; left: 0; right: 0; height: 6px; border-radius: 3px; background: var(--c); box-shadow: 0 0 0 1px rgba(0, 0, 0, 0.5); transition: bottom 60ms linear; }
  .fader.active .thumb { transition: none; }
  .fader.muted .thumb { background: var(--danger); }
</style>
