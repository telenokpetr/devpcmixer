<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from '../client.svelte'
  import { DASH, fmtClock, fmtGb, fmtNum, fmtPercent, fmtPower, fmtRate, fmtTemp, levelColor } from '../format'
  import Sparkline from './Sparkline.svelte'
  import Bar from './Bar.svelte'

  onMount(() => client.watchMetrics())

  const m = $derived(client.metrics)
  const h = $derived(client.history)
  const hw = $derived(client.hardware)
  const hasData = $derived(client.metricsAt > 0)

  const series = (id: string) => h[id] ?? []
  const has = (id: string) => m[id] !== null && m[id] !== undefined

  // Видеопамять в ГБ считаем из процента и объёма не можем: карта отдаёт только процент.
  const ramTotal = $derived(hw?.ramTotalGb ?? null)
</script>

{#if client.metricWarnings.length > 0}
  <div class="warn" role="status">
    {#each client.metricWarnings as w}<p>{w}</p>{/each}
  </div>
{/if}

{#if !hasData}
  <p class="waiting muted">Ждём первые показания…</p>
{:else}
  <section class="grid">
    <!-- CPU -->
    <article class="card">
      <header><h2>CPU</h2><span class="muted name">{hw?.cpuName ?? ''}</span></header>
      <div class="hero">
        <span class="big num" style:color={levelColor(m['cpu.load'])}>{fmtPercent(m['cpu.load'])}</span>
        <div class="spark"><Sparkline values={series('cpu.load')} max={100} /></div>
      </div>
      <dl>
        <div><dt>Температура</dt><dd class="num">{fmtTemp(m['cpu.temp'])}</dd></div>
        <div><dt>Частота</dt><dd class="num">{fmtClock(m['cpu.clock'])}</dd></div>
        <div><dt>Мощность</dt><dd class="num">{fmtPower(m['cpu.power'])}</dd></div>
      </dl>
      {#if client.cores.length > 0}
        <div class="cores" style:--n={client.cores.length}>
          {#each client.cores as c, i}
            <div class="core" title="Ядро {i + 1}: {fmtNum(c, 0)}%">
              <div class="corefill" style:height="{Math.min(100, c)}%" style:background={levelColor(c)}></div>
            </div>
          {/each}
        </div>
      {/if}
    </article>

    <!-- GPU -->
    {#if has('gpu.load') || has('gpu.temp') || hw?.gpuName}
      <article class="card">
        <header><h2>GPU</h2><span class="muted name">{hw?.gpuName ?? ''}</span></header>
        <div class="hero">
          <span class="big num" style:color={levelColor(m['gpu.load'])}>{fmtPercent(m['gpu.load'])}</span>
          <div class="spark"><Sparkline values={series('gpu.load')} max={100} /></div>
        </div>
        <dl>
          <div><dt>Температура</dt><dd class="num">{fmtTemp(m['gpu.temp'])}</dd></div>
          <div><dt>Частота</dt><dd class="num">{fmtClock(m['gpu.clock'])}</dd></div>
          <div><dt>Мощность</dt><dd class="num">{fmtPower(m['gpu.power'])}</dd></div>
        </dl>
        <Bar value={m['gpu.mem']} label="Видеопамять" trailing={fmtPercent(m['gpu.mem'])} />
      </article>
    {/if}

    <!-- RAM -->
    <article class="card">
      <header><h2>Память</h2><span class="muted name">{ramTotal ? `${fmtNum(ramTotal, 1)} ГБ всего` : ''}</span></header>
      <div class="hero">
        <span class="big num" style:color={levelColor(m['ram.load'], 75, 90)}>{fmtPercent(m['ram.load'])}</span>
        <div class="spark"><Sparkline values={series('ram.load')} max={100} /></div>
      </div>
      <dl>
        <div><dt>Занято</dt><dd class="num">{fmtGb(m['ram.used'])}</dd></div>
        <div><dt>Свободно</dt><dd class="num">{ramTotal && has('ram.used') ? fmtGb(ramTotal - (m['ram.used'] as number)) : DASH}</dd></div>
      </dl>
    </article>

    <!-- Сеть -->
    <article class="card">
      <header><h2>Сеть</h2></header>
      <div class="net">
        <div>
          <span class="muted label">↓ Загрузка</span>
          <span class="big sm num">{fmtRate(m['net.down'])}</span>
          <Sparkline values={series('net.down')} color="var(--ok)" />
        </div>
        <div>
          <span class="muted label">↑ Отдача</span>
          <span class="big sm num">{fmtRate(m['net.up'])}</span>
          <Sparkline values={series('net.up')} color="var(--accent)" />
        </div>
      </div>
    </article>

    <!-- Диски -->
    <article class="card">
      <header><h2>Диски</h2></header>
      <div class="hero">
        <span class="big num" style:color={levelColor(m['disk.activity'], 60, 90)}>{fmtPercent(m['disk.activity'])}</span>
        <div class="spark"><Sparkline values={series('disk.activity')} max={100} /></div>
      </div>
      <dl>
        <div><dt>Чтение</dt><dd class="num">{fmtRate(m['disk.read'])}</dd></div>
        <div><dt>Запись</dt><dd class="num">{fmtRate(m['disk.write'])}</dd></div>
      </dl>
      <div class="drives">
        {#each hw?.drives ?? [] as d (d.letter)}
          <Bar
            value={m['disk.used.' + d.letter]}
            label="{d.letter}:{d.label ? ' ' + d.label : ''}"
            trailing="{fmtPercent(m['disk.used.' + d.letter])} из {fmtNum(d.totalGb, 0)} ГБ"
            warn={80}
            crit={92}
          />
        {/each}
      </div>
    </article>
  </section>
{/if}

<style>
  .warn { margin: 0 16px 12px; padding: 10px 14px; border-radius: 10px; background: rgba(var(--accent-rgb), 0.1); border: 1px solid rgba(var(--accent-rgb), 0.35); font-size: 14px; line-height: 1.35; }
  .waiting { padding: 32px 16px; text-align: center; }

  .grid {
    display: grid; gap: 12px; padding: 0 16px 16px;
    grid-template-columns: repeat(auto-fill, minmax(300px, 1fr));
    align-items: start;
  }
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: 14px; padding: 14px 16px; display: flex; flex-direction: column; gap: 12px; min-width: 0; }
  header { display: flex; align-items: baseline; justify-content: space-between; gap: 12px; }
  h2 { margin: 0; font-size: 15px; font-weight: 500; letter-spacing: 0.02em; }
  .name { font-size: 12px; overflow: hidden; text-overflow: ellipsis; white-space: nowrap; }

  .hero { display: flex; align-items: center; gap: 16px; }
  .spark { flex: 1; min-width: 0; }
  .big { font-size: 40px; font-weight: 300; line-height: 1; }
  .big.sm { font-size: 24px; display: block; margin: 2px 0 6px; }
  .num { font-variant-numeric: tabular-nums; }

  dl { margin: 0; display: grid; grid-template-columns: repeat(auto-fit, minmax(90px, 1fr)); gap: 8px 12px; }
  dl > div { display: flex; flex-direction: column; gap: 2px; }
  dt { font-size: 12px; color: var(--fg-muted); }
  dd { margin: 0; font-size: 17px; font-weight: 500; }

  .cores { display: grid; grid-template-columns: repeat(var(--n), 1fr); gap: 3px; height: 34px; }
  .core { background: var(--well); border-radius: 3px; display: flex; align-items: flex-end; overflow: hidden; }
  .corefill { width: 100%; transition: height 400ms ease; }

  .net { display: grid; gap: 14px; }
  .label { font-size: 12px; }
  .drives { display: flex; flex-direction: column; gap: 10px; }
</style>
