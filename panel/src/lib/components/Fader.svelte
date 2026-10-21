<script lang="ts">
  import { onDestroy } from 'svelte'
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
  const marks = Array.from({ length: 21 }, (_, i) => i * 5)
  const labels = [0, 25, 50, 75, 100]
  let pointer: number | null = null
  onDestroy(() => { if (pointer !== null) { pointer = null; onend?.() } })

  function valueAt(clientY: number): number {
    if (!track) return value
    const r = track.getBoundingClientRect()
    const frac = 1 - (clientY - r.top) / Math.max(1, r.height)
    return Math.round(Math.min(1, Math.max(0, frac)) * 100)
  }

  function down(e: PointerEvent) {
    if (disabled || pointer !== null || (e.pointerType === 'mouse' && e.button !== 0)) return
    e.preventDefault()
    pointer = e.pointerId
    active = true
    track?.setPointerCapture(e.pointerId)
    onstart?.()
    onchange(valueAt(e.clientY))
  }

  function move(e: PointerEvent) {
    if (pointer === e.pointerId) onchange(valueAt(e.clientY))
  }

  function up(e: PointerEvent) {
    if (pointer !== e.pointerId) return
    pointer = null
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
  onlostpointercapture={up}
  onkeydown={key}
  style:--c={color}
>
  <div class="fill" style:height="{value}%"></div>
  <div class="thumb" style:bottom="calc({value}% - 3px)"></div>
  <div class="fader-scale" aria-hidden="true">
    {#each marks as mark}<i class:major={mark % 25 === 0} style:bottom={`${mark}%`}></i>{/each}
    {#each labels as mark}<span style:bottom={`${mark}%`}>{mark}</span>{/each}
  </div>
</div>

<style>
  .fader {
    position: relative; flex: 1; min-width: 80px; border-radius: 8px; background: transparent;
    border: 0; touch-action: none; cursor: ns-resize; overflow: visible; outline: none;
  }
  .fader:before { content: ''; position: absolute; left: calc(30% - 6px); top: 0; bottom: 0; width: 12px; border-radius: 6px; background: linear-gradient(90deg, #c9c9d0, #fafafd 40%, #eeeef2 65%, #d4d4dd); border: 1px solid #f8f8fc; box-shadow: 0 1px 0 #ffffff1f; }
  .fader:focus-visible { box-shadow: 0 0 0 2px var(--accent); }
  .fader.disabled { opacity: 0.35; cursor: not-allowed; }
  .fill { display: none; }
  .fader.active .fill { transition: none; }
  .fader.muted .fill { background: var(--danger); opacity: 0.25; }
  .thumb { position: absolute; left: calc(30% - 22px); width: 44px; height: 30px; margin-bottom: -12px; border-radius: 5px; background: linear-gradient(transparent 45%, #fff7f1 46%, #fff7f1 53%, transparent 54%), linear-gradient(110deg, #ff9c9e, #f35e66 12%, #c82b3c 23%, #e84a56 40%, #d63544 75%, #941d2c); border: 1px solid #ff848b; border-bottom: 3px solid #771a28; border-right: 3px solid #a01f2d; box-shadow: inset 2px 2px 1px #ffffff73, inset -2px -2px 2px #48040d59, 0 3px 2px #000a, 0 6px 7px #0005; transition: bottom 60ms linear; z-index: 1; }
  .fader.active .thumb { transition: none; }
  .fader-scale { position: absolute; left: calc(30% + 28px); top: 0; bottom: 0; width: 28px; pointer-events: none; color: #fff; }
  .fader-scale i { position: absolute; left: 0; width: 5px; height: 1px; background: #fffc; }
  .fader-scale i.major { width: 8px; height: 2px; background: #fff; }
  .fader-scale span { position: absolute; left: 11px; font: 600 10px Helvetica, Arial, sans-serif; transform: translateY(50%); }
</style>
