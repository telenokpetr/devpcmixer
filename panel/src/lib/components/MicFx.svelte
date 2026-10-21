<script lang="ts">
  import { ui } from '../ui.svelte'
  let { compact = false }: { compact?: boolean } = $props()
  import { client } from '../client.svelte'
  import { faderRange } from '../faderRange'
  import type { MicConfig } from '../protocol'

  const mic = $derived(client.mic)
  const meters = $derived(client.micMeters)
  const cfg = $derived(mic?.config ?? null)
  const outputs = $derived(client.devices.filter(d => d.flow === 'render'))

  const PRESETS = [
    { id: 'clean', name: 'Без обработки' },
    { id: 'stream', name: 'Стрим' },
    { id: 'call', name: 'Звонок' },
    { id: 'podcast', name: 'Подкаст' },
  ]

  // Правки собираются и уходят на ПК одним сообщением: ползунок не заваливает агент запросами
  let timer: ReturnType<typeof setTimeout> | undefined
  function change(mutate: (c: MicConfig) => void) {
    if (!cfg) return
    const next: MicConfig = JSON.parse(JSON.stringify(cfg))
    mutate(next)
    next.preset = ''
    client.setMicConfig(next)
    clearTimeout(timer)
    timer = setTimeout(() => client.setMicConfig(next), 120)
  }

  /** Шкала уровня: от -60 до 0 дБ в проценты. */
  const level = (db: number | undefined) => Math.round(Math.min(100, Math.max(0, ((db ?? -90) + 60) / 60 * 100)))
  const fmt = (db: number | undefined) => (db === undefined || db < -80 ? '—' : `${db.toFixed(0)} дБ`)
</script>

{#snippet slider(label: string, value: number, min: number, max: number, step: number, unit: string, onInput: (v: number) => void, disabled = false)}
  <label class="slider" class:off={disabled}>
    <span class="lbl">{label}</span>
    <input use:faderRange={value} type="range" {min} {max} {step} {value} {disabled} aria-label={label} oninput={e => onInput(Number((e.target as HTMLInputElement).value))} />
    <span class="val num">{value}{unit}</span>
  </label>
{/snippet}

<section class="micfx">
  {#if !cfg || !mic}
    <p class="muted">Загрузка…</p>
  {:else}
    <article class="card">
      <header class="head">
        <div>
          <h2>Обработка микрофона</h2>
          <span class="muted">Шумоподавление, гейт, эквалайзер, компрессор. Результат уходит на виртуальный кабель, и приложения берут его как микрофон.</span>
        </div>
        <button type="button" class="switch" class:on={cfg.enabled} aria-pressed={cfg.enabled} onclick={() => client.micEnable(!cfg.enabled)}>
          {cfg.enabled ? 'Включено' : 'Выключено'}
        </button>
      </header>

      <p class="status" class:ok={mic.status.running} class:bad={cfg.enabled && !mic.status.running}>{mic.status.message}</p>

      {#if !compact}
      <div class="devices">
        <label>Микрофон
          <select value={cfg.inputDeviceId ?? ''} onchange={e => change(c => { c.inputDeviceId = (e.target as HTMLSelectElement).value || null })}>
            <option value="">По умолчанию (микрофон связи)</option>
            {#each mic.inputs ?? [] as i}<option value={i.id}>{i.name}</option>{/each}
          </select>
        </label>
        <label>Куда отправлять (виртуальный кабель)
          <select value={cfg.outputDeviceId ?? ''} onchange={e => change(c => { c.outputDeviceId = (e.target as HTMLSelectElement).value || null })}>
            <option value="">Не выбрано</option>
            {#each outputs as d}<option value={d.id}>{d.name}{d.name.includes('16 Ch') ? ' (рекомендуется)' : ''}</option>{/each}
          </select>
        </label>
      </div>
      <p class="muted hint">В Discord, OBS или игре выберите микрофоном другой конец этого кабеля (для «CABLE In 16 Ch» это «CABLE 16 Output»).
        Если микрофон Bluetooth-наушников переключает их в режим гарнитуры и звук ухудшается, выберите здесь другой микрофон.</p>

      {/if}
      <div class="meters" aria-label="Уровни">
        <div class="meter"><span class="lbl">Вход</span><div class="bar"><i style:width="{level(meters?.inputDb)}%"></i></div><span class="val num">{fmt(meters?.inputDb)}</span></div>
        <div class="meter"><span class="lbl">Выход</span><div class="bar"><i class="out" style:width="{level(meters?.outputDb)}%"></i></div><span class="val num">{fmt(meters?.outputDb)}</span></div>
        <div class="meter"><span class="lbl">Сжатие</span><div class="bar"><i class="red" style:width="{Math.min(100, (meters?.reductionDb ?? 0) * 5)}%"></i></div><span class="val num">{(meters?.reductionDb ?? 0).toFixed(0)} дБ</span></div>
        {#if cfg.gate.enabled}<span class="gate" class:open={meters?.gateOpen}>Гейт: {meters?.gateOpen ? 'открыт' : 'закрыт'}</span>{/if}
      </div>
    </article>

    {#if compact}
      <button type="button" onclick={() => ui.openSettings('mic')}>Настроить микрофон: усиление, эквалайзер и эффекты →</button>
    {:else}
    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.toAudience} onchange={e => change(c => { c.toAudience = (e.target as HTMLInputElement).checked })} /> <b>Голос в микс Audience</b> <span class="muted">зрители на стриме услышат вас вместе с игрой</span></label>
      {@render slider('Громкость', Math.round(cfg.audienceLevel * 100), 0, 150, 5, '%', v => change(c => { c.audienceLevel = v / 100 }), !cfg.toAudience)}
    </article>

    <article class="card">
      <h3>Наборы настроек</h3>
      <div class="presets">
        {#each PRESETS as p}
          <button type="button" class:on={cfg.preset === p.id} onclick={() => client.micPreset(p.id)}>{p.name}</button>
        {/each}
      </div>
    </article>

    <article class="card">
      <h3>Усиление</h3>
      {@render slider('Вход', cfg.inputGainDb, -24, 24, 1, ' дБ', v => change(c => { c.inputGainDb = v }))}
      {@render slider('Выход', cfg.outputGainDb, -24, 24, 1, ' дБ', v => change(c => { c.outputGainDb = v }))}
      <label class="check"><input type="checkbox" checked={cfg.highPass} onchange={e => change(c => { c.highPass = (e.target as HTMLInputElement).checked })} /> Убирать гул и стуки ниже</label>
      {@render slider('Частота', cfg.highPassHz, 40, 200, 5, ' Гц', v => change(c => { c.highPassHz = v }), !cfg.highPass)}
    </article>

    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.denoise.enabled} onchange={e => change(c => { c.denoise.enabled = (e.target as HTMLInputElement).checked })} /> <b>Шумоподавление</b> <span class="muted">фон вентилятора, компьютера, комнаты</span></label>
      {@render slider('Сила', Math.round(cfg.denoise.strength * 100), 0, 100, 5, '%', v => change(c => { c.denoise.strength = v / 100 }), !cfg.denoise.enabled)}
    </article>

    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.gate.enabled} onchange={e => change(c => { c.gate.enabled = (e.target as HTMLInputElement).checked })} /> <b>Шумовой гейт</b> <span class="muted">глушит микрофон в паузах</span></label>
      {@render slider('Порог', cfg.gate.thresholdDb, -80, -20, 1, ' дБ', v => change(c => { c.gate.thresholdDb = v }), !cfg.gate.enabled)}
      {@render slider('Удержание', cfg.gate.holdMs, 0, 500, 10, ' мс', v => change(c => { c.gate.holdMs = v }), !cfg.gate.enabled)}
      {@render slider('Спад', cfg.gate.releaseMs, 20, 1000, 10, ' мс', v => change(c => { c.gate.releaseMs = v }), !cfg.gate.enabled)}
    </article>

    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.eq.enabled} onchange={e => change(c => { c.eq.enabled = (e.target as HTMLInputElement).checked })} /> <b>Эквалайзер</b></label>
      {@render slider('Низкие', cfg.eq.lowDb, -15, 15, 0.5, ' дБ', v => change(c => { c.eq.lowDb = v }), !cfg.eq.enabled)}
      {@render slider('Средние', cfg.eq.midDb, -15, 15, 0.5, ' дБ', v => change(c => { c.eq.midDb = v }), !cfg.eq.enabled)}
      {@render slider('Частота средних', cfg.eq.midHz, 300, 5000, 50, ' Гц', v => change(c => { c.eq.midHz = v }), !cfg.eq.enabled)}
      {@render slider('Высокие', cfg.eq.highDb, -15, 15, 0.5, ' дБ', v => change(c => { c.eq.highDb = v }), !cfg.eq.enabled)}
    </article>

    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.compressor.enabled} onchange={e => change(c => { c.compressor.enabled = (e.target as HTMLInputElement).checked })} /> <b>Компрессор</b> <span class="muted">выравнивает громкость тихих и громких фраз</span></label>
      {@render slider('Порог', cfg.compressor.thresholdDb, -50, 0, 1, ' дБ', v => change(c => { c.compressor.thresholdDb = v }), !cfg.compressor.enabled)}
      {@render slider('Степень', cfg.compressor.ratio, 1, 12, 0.5, ' : 1', v => change(c => { c.compressor.ratio = v }), !cfg.compressor.enabled)}
      {@render slider('Атака', cfg.compressor.attackMs, 1, 100, 1, ' мс', v => change(c => { c.compressor.attackMs = v }), !cfg.compressor.enabled)}
      {@render slider('Спад', cfg.compressor.releaseMs, 20, 800, 10, ' мс', v => change(c => { c.compressor.releaseMs = v }), !cfg.compressor.enabled)}
      {@render slider('Подъём громкости', cfg.compressor.makeupDb, 0, 18, 0.5, ' дБ', v => change(c => { c.compressor.makeupDb = v }), !cfg.compressor.enabled)}
    </article>

    <article class="card">
      <label class="check big"><input type="checkbox" checked={cfg.limiter.enabled} onchange={e => change(c => { c.limiter.enabled = (e.target as HTMLInputElement).checked })} /> <b>Ограничитель</b> <span class="muted">не даёт крику хрипеть</span></label>
      {@render slider('Потолок', cfg.limiter.ceilingDb, -12, 0, 0.5, ' дБ', v => change(c => { c.limiter.ceilingDb = v }), !cfg.limiter.enabled)}
    </article>
    {/if}
  {/if}
</section>

<style>
  .micfx { padding: 12px 16px 32px; display: flex; flex-direction: column; gap: 12px; max-width: 760px; width: 100%; margin: 0 auto; }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 14px 16px; display: flex; flex-direction: column; gap: 8px; }
  h2 { margin: 0; font-size: 18px; font-weight: 500; }
  h3 { margin: 0; font-size: 14px; font-weight: 500; text-transform: uppercase; letter-spacing: .1em; color: var(--fg-muted); }
  .head { display: flex; gap: 12px; align-items: flex-start; justify-content: space-between; }
  .switch { min-width: 120px; font-weight: 600; flex-shrink: 0; }
  .switch.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); }
  .status { font-size: 13px; color: var(--fg-muted); }
  .status.ok { color: var(--ok); }
  .status.bad { color: var(--danger); }
  .devices { display: grid; grid-template-columns: repeat(auto-fit, minmax(240px, 1fr)); gap: 10px; }
  .devices label { display: flex; flex-direction: column; gap: 4px; font-size: 12px; color: var(--fg-muted); }
  .hint { font-size: 12px; margin: 0; }
  .meters { display: flex; flex-direction: column; gap: 6px; margin-top: 4px; }
  .meter { display: grid; grid-template-columns: 64px 1fr 56px; align-items: center; gap: 8px; font-size: 12px; }
  .bar { height: 10px; border-radius: 5px; background: var(--well); overflow: hidden; border: 1px solid var(--line); }
  .bar i { display: block; height: 100%; background: var(--accent-hi); transition: width .08s linear; }
  .bar i.out { background: var(--ok); }
  .bar i.red { background: var(--danger); }
  .gate { font-size: 12px; color: var(--fg-muted); }
  .gate.open { color: var(--ok); }
  .presets { display: flex; flex-wrap: wrap; gap: 8px; }
  .presets button { flex: 1 1 120px; }
  .presets button.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
  .slider { display: grid; grid-template-columns: 130px 1fr 72px; align-items: center; gap: 10px; font-size: 13px; }
  .slider.off { opacity: 0.45; }
  .slider input[type='range'] { height: 28px; accent-color: var(--accent); }
  .val { text-align: right; font-variant-numeric: tabular-nums; }
  .check { display: flex; align-items: center; gap: 8px; font-size: 14px; flex-wrap: wrap; }
  .check input { width: 20px; height: 20px; }
  .check.big { font-size: 15px; }
  @media (max-width: 520px) { .slider { grid-template-columns: 90px 1fr 60px; } .head { flex-direction: column; } }
</style>
