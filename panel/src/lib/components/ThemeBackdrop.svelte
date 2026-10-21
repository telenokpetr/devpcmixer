<script lang="ts">
  /**
   * Анимированный фон тем из набора «Steampunk clock design» (латунь, ночь, графит, Хэллоуин, G-Shock, чертёж):
   * вращающиеся шестерни, плывущие медные пятна, мерцающие звёзды, летучие мыши, угольки, радужные частицы, бегущая линия.
   * Формулы движения перенесены из компонента Backdrop набора. Кадры рисуются раз в 60 мс, пока вкладка видна.
   */
  import { onMount } from 'svelte'
  import { design } from '../design.svelte'

  const ANIMATED = ['brass', 'night', 'mono', 'halloween', 'gs-rainbow', 'gs-violet', 'gs-red', 'gs-green', 'blueprint']
  const kind = $derived(design.value.scheme)
  const enabled = $derived(design.value.animatedBg && ANIMATED.includes(kind))

  let sec = $state(0)
  let reduced = false

  onMount(() => {
    reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches ?? false
    const t0 = performance.now()
    let timer: ReturnType<typeof setInterval> | undefined
    const start = () => { if (!timer && !reduced) timer = setInterval(() => (sec = (performance.now() - t0) / 1000), 60) }
    const stop = () => { if (timer) { clearInterval(timer); timer = undefined } }
    const visibility = () => (document.hidden ? stop() : start())
    document.addEventListener('visibilitychange', visibility)
    start()
    return () => { stop(); document.removeEventListener('visibilitychange', visibility) }
  })

  const f = (n: number) => n.toFixed(1)
  const rnd = (i: number, k: number) => { const x = Math.sin(i * 127.1 + k * 311.7) * 43758.5453; return x - Math.floor(x) }
  const mix = (c: string, p: number) => `color-mix(in srgb, ${c} ${p}%, transparent)`
  const frac = (s: number, i: number, sp: number, k: number) => (s * sp + rnd(i, k)) % 1

  // ---- шестерни: зубчатые цепочки, связанные зацеплением ----
  interface GearDef { T: number; x?: number; y?: number; p?: number; a?: number; r?: number; ar?: number; path?: string; h?: string }
  function gearPath(T: number, r: number) {
    const P = 2 * Math.PI / T, ro = r + r * 0.04 + 2, rr = r - r * 0.06 - 2
    let o = ''
    for (let k = 0; k < T; k++) {
      const c = k * P
      ;[[rr, c - 0.45 * P], [ro, c - 0.2 * P], [ro, c + 0.2 * P], [rr, c + 0.45 * P]].forEach(([q, a], j) => {
        o += (k === 0 && j === 0 ? 'M' : 'L') + f(q * Math.cos(a)) + ' ' + f(q * Math.sin(a))
      })
    }
    const ri = rr * 0.78
    const circ = (q: number) => `M${f(q)} 0A${f(q)} ${f(q)} 0 1 0 ${f(-q)} 0A${f(q)} ${f(q)} 0 1 0 ${f(q)} 0Z`
    return o + 'Z' + circ(ri)
  }
  function chain(defs: GearDef[]) {
    defs.forEach(g => {
      g.r = g.T * 5
      if (g.p !== undefined) {
        const p = defs[g.p], a = (g.a! * Math.PI) / 180, d = p.r! + g.r
        g.x = p.x! + d * Math.cos(a); g.y = p.y! + d * Math.sin(a); g.ar = a
      }
      g.path = gearPath(g.T, g.r); g.h = f(g.r * 0.2)
    })
    return defs
  }
  const set1 = chain([{ T: 40, x: 90, y: 860 }, { p: 0, a: -30, T: 26 }, { p: 1, a: -75, T: 34 }, { p: 2, a: -20, T: 20 }])
  const set2 = chain([{ T: 46, x: 1520, y: 60 }, { p: 0, a: 150, T: 30 }, { p: 1, a: 100, T: 22 }, { p: 1, a: 200, T: 36 }])

  function gearSet(s: number, defs: GearDef[], opacity: number, speed: number) {
    const rot: number[] = []
    defs.forEach((g, i) => {
      if (g.p === undefined) rot[i] = s * speed
      else { const ap = (g.ar! * 180) / Math.PI; rot[i] = ap + 180 + 180 / g.T - (defs[g.p].T / g.T) * (rot[g.p] - ap) }
    })
    return defs.map((g, i) => ({ t: `translate(${f(g.x!)} ${f(g.y!)}) rotate(${f(rot[i])})`, p: g.path!, h: g.h!, o: opacity }))
  }

  const RAINBOW = ['#ff4d4d', '#ff7a1a', '#ffb81a', '#e6e61a', '#8ce61a', '#2ee65a', '#1ae6b8', '#1ab8e6', '#1a6ee6', '#6a4de6', '#a64de6', '#e64da6']

  const scene = $derived.by(() => {
    const k = kind, s = sec
    const blobs: string[] = [], bats: { t: string; o: number }[] = [], gears: { t: string; p: string; h: string; o: number }[] = []
    if (k === 'brass' || k === 'mono' || k === 'blueprint') {
      const o = k === 'brass' ? 0.3 : 0.2
      gears.push(...gearSet(s, set1, o, 4), ...gearSet(s, set2, o, -3.5))
    }
    if (k.startsWith('gs-')) {
      blobs.push(`position:absolute;inset:0;background-image:repeating-linear-gradient(45deg,rgba(255,255,255,0.035) 0 2px,transparent 2px 22px);background-position:${f(s * 9)}px 0`)
      blobs.push(`position:absolute;left:50%;bottom:-30%;width:90%;height:70%;margin-left:-45%;filter:blur(60px);border-radius:50%;background:${mix('var(--accent)', 16 + Math.sin(s / 1.6) * 5)}`)
      if (k === 'gs-rainbow') {
        for (let i = 0; i < 36; i++) {
          const p = frac(s, i, 0.015 + rnd(i, 1) * 0.02, 2), sz = 4 + rnd(i, 3) * 9
          blobs.push(`position:absolute;left:${f(rnd(i, 4) * 100 + Math.sin(s * 0.6 + i) * 2)}%;top:${f(104 - p * 110)}%;width:${f(sz)}px;height:${f(sz)}px;border-radius:50%;background:${RAINBOW[i % 12]};opacity:${f(Math.sin(p * Math.PI) * 0.7)}`)
        }
      } else {
        blobs.push(`position:absolute;left:0;right:0;top:${f(((s / 7) % 1) * 120 - 10)}%;height:3px;background:${mix('var(--accent)', 45)};box-shadow:0 0 18px var(--accent)`)
      }
    }
    if (k === 'brass') {
      for (let i = 0; i < 9; i++) {
        const p = frac(s, i, 0.012 + rnd(i, 1) * 0.01, 2), sz = 160 + rnd(i, 3) * 220
        blobs.push(`position:absolute;left:${f(rnd(i, 4) * 100 + Math.sin(s / 7 + i) * 4)}%;top:${f(105 - p * 125)}%;width:${f(sz)}px;height:${f(sz)}px;margin-left:${f(-sz / 2)}px;border-radius:50%;filter:blur(26px);opacity:${f(Math.sin(p * Math.PI) * 0.9)};background:radial-gradient(circle,${mix('var(--accent)', 20)},transparent 70%)`)
      }
    }
    if (k === 'night') {
      for (let i = 0; i < 80; i++) {
        const sz = 1 + rnd(i, 1) * 2
        blobs.push(`position:absolute;left:${f(rnd(i, 2) * 100)}%;top:${f(rnd(i, 3) * 100)}%;width:${f(sz)}px;height:${f(sz)}px;border-radius:50%;background:var(--accent-hi);opacity:${f(0.15 + 0.85 * Math.abs(Math.sin(s * (0.4 + rnd(i, 4) * 0.9) + i * 7)))};box-shadow:${sz > 2.4 ? '0 0 6px var(--accent)' : 'none'}`)
      }
      for (let i = 0; i < 3; i++) {
        blobs.push(`position:absolute;left:${f(((s * 0.6 + i * 40) % 160) - 30)}%;top:${58 + i * 14}%;width:55%;height:34%;margin-left:-27%;filter:blur(50px);border-radius:50%;background:${mix('var(--accent)', 9)}`)
      }
      const q = (s / 11) % 1
      if (q < 0.1) { const u = q / 0.1; bats.push({ t: `translate(${f(300 + u * 700)} ${f(80 + u * 260)}) rotate(28) scale(0.5 1)`, o: Math.sin(u * Math.PI) * 0.9 }) }
    }
    if (k === 'mono') {
      for (let i = 0; i < 40; i++) {
        blobs.push(`position:absolute;left:${f((rnd(i, 1) * 100 + s * (0.4 + rnd(i, 2) * 0.8)) % 100)}%;top:${f((rnd(i, 3) * 100 + s * 0.3) % 100)}%;width:2px;height:2px;background:var(--accent);opacity:${f(0.1 + 0.3 * rnd(i, 5))}`)
      }
      blobs.push(`position:absolute;left:0;right:0;top:${f(((s / 9) % 1) * 130 - 15)}%;height:14%;background:linear-gradient(transparent,${mix('var(--accent)', 8)},transparent)`)
    }
    if (k === 'blueprint') {
      const o = (s * 6) % 48
      blobs.push(`position:absolute;inset:-48px;transform:translate(${f(o)}px,${f(o)}px);background-image:linear-gradient(var(--line) 1px,transparent 1px),linear-gradient(90deg,var(--line) 1px,transparent 1px);background-size:48px 48px`)
    }
    if (k === 'halloween') {
      blobs.push(`position:absolute;right:8%;top:-18%;width:60vmin;height:60vmin;border-radius:50%;background:radial-gradient(circle,${mix('#f1d54a', 24 + Math.sin(s / 2.2) * 6)},transparent 68%)`)
      for (let i = 0; i < 3; i++) {
        blobs.push(`position:absolute;left:${f(((s * 0.9 + i * 55) % 170) - 40)}%;bottom:-${6 + i * 3}%;width:70%;height:30%;margin-left:-35%;filter:blur(40px);border-radius:50%;background:${mix('var(--accent-hi)', 12)}`)
      }
      for (let i = 0; i < 18; i++) {
        const p = frac(s, i, 0.02 + rnd(i, 1) * 0.03, 2), sz = 3 + rnd(i, 3) * 4
        blobs.push(`position:absolute;left:${f(rnd(i, 4) * 100 + Math.sin(s * 0.8 + i) * 3)}%;top:${f(104 - p * 112)}%;width:${f(sz)}px;height:${f(sz)}px;border-radius:50%;background:#ff8a2a;box-shadow:0 0 10px 2px #ff7a1a;opacity:${f(Math.sin(p * Math.PI) * (0.5 + 0.5 * Math.sin(s * 3 + i)))}`)
      }
      for (let i = 0; i < 6; i++) {
        const sp = 0.012 + rnd(i, 1) * 0.01, p = frac(s, i, sp, 2), dir = i % 2 ? -1 : 1
        const x = dir > 0 ? -120 + p * 1840 : 1720 - p * 1840, y = 120 + rnd(i, 3) * 460 + Math.sin(p * 20 + i) * 40
        const fl = 0.35 + 0.65 * Math.abs(Math.sin(s * 9 + i * 2))
        bats.push({ t: `translate(${f(x)} ${f(y)}) scale(${f(dir * (1.3 + rnd(i, 4)))} ${f(fl * (1.3 + rnd(i, 4)))})`, o: 0.9 })
      }
    }
    return { blobs, bats, gears }
  })
</script>

{#if enabled}
  <div class="backdrop" aria-hidden="true">
    {#each scene.blobs as style}<div {style}></div>{/each}
    <svg viewBox="0 0 1600 900" preserveAspectRatio="xMidYMid slice" fill="none" stroke="var(--accent)" stroke-width="1.5" stroke-linejoin="round">
      {#each scene.gears as g}
        <g transform={g.t} opacity={g.o}><path d={g.p}></path><circle r={g.h}></circle></g>
      {/each}
      {#each scene.bats as b}
        <g transform={b.t} fill="var(--bg)" stroke="var(--accent-hi)" stroke-width="1" opacity={b.o}>
          <path d="M0 0C-8-10-22-10-30-2C-24-4-18 0-14 6C-10 2-5 4 0 10C5 4 10 2 14 6C18 0 24-4 30-2C22-10 8-10 0 0Z"></path>
        </g>
      {/each}
    </svg>
  </div>
{/if}

<style>
  .backdrop { position: fixed; inset: 0; z-index: -1; overflow: hidden; pointer-events: none; }
  .backdrop svg { position: absolute; inset: 0; width: 100%; height: 100%; }
</style>
