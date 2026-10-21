<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from '../client.svelte'
  import { weatherIcon, signed, sysView, factOf, loadFacts, type Fact } from '../steampunk'

  let { show = ['weather', 'system', 'fact'] }: { show?: ('weather' | 'system' | 'fact')[] } = $props()

  let now = $state(new Date())
  let facts = $state<Fact[] | null>(null)
  onMount(() => {
    const unwatch = client.watchMetrics()
    const i = setInterval(() => (now = new Date()), 30000)
    const ac = new AbortController()
    loadFacts(new Date(), ac.signal).then(r => (facts = r))
    return () => { unwatch(); clearInterval(i); ac.abort() }
  })

  const w = $derived(client.weather)
  const wi = $derived(w ? weatherIcon(w.code) : null)
  const sys = $derived(sysView(client.metrics, client.internet?.report ?? null))
  const fact = $derived(factOf(facts, now))
</script>

{#if show.includes('weather')}
  <section class="card">
    <h4>Погода</h4>
    {#if w && wi}
      <div class="wx">
        <svg viewBox="0 0 24 24" width="44" height="44" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round"><path d={wi.icon} /></svg>
        <div><b class="num">{signed(w.temperature)}</b><small>{w.city} · {wi.desc}</small>
          <small>ощущается {signed(w.feelsLike)} · ветер {Math.round(w.windSpeed ?? 0)} м/с · {Math.round(w.humidity ?? 0)}%</small></div>
      </div>
    {:else}<small>Нет данных о погоде</small>{/if}
  </section>
{/if}
{#if show.includes('system')}
  <section class="card">
    <h4>Система</h4>
    <div class="sig" title={sys.label}>
      {#each [1, 2, 3, 4] as n}<i class:on={n <= sys.bars} style:height="{4 + n * 4}px"></i>{/each}
      <small>{sys.label} · {sys.net}</small>
    </div>
    {#each sys.rows as r}
      <div class="bar"><span>{r.name}</span><div><i class:hot={r.hot} style:width="{r.pct}%"></i></div><b class="num">{r.val}</b></div>
    {/each}
  </section>
{/if}
{#if show.includes('fact')}
  <section class="card">
    <h4>Факт дня · {fact.label}</h4>
    <p><b class="num">{fact.year}</b> {fact.text}</p>
  </section>
{/if}

<style>
  .card { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); padding: 12px 14px; display: flex; flex-direction: column; gap: 8px; min-width: 0; color: var(--fg); }
  h4 { margin: 0; font-size: 11px; letter-spacing: .12em; text-transform: uppercase; color: var(--fg-muted); font-weight: 600; }
  small { display: block; color: var(--fg-muted); font-size: 12px; }
  p { margin: 0; font-size: 13px; line-height: 1.4; }
  .wx { display: flex; gap: 12px; align-items: center; color: var(--accent); }
  .wx b { font-size: 28px; color: var(--fg); font-weight: 500; }
  .sig { display: flex; align-items: flex-end; gap: 3px; }
  .sig i { width: 5px; background: var(--line); border-radius: 1px; }
  .sig i.on { background: var(--accent); }
  .sig small { margin-left: 8px; align-self: center; }
  .bar { display: grid; grid-template-columns: 36px 1fr auto; gap: 8px; align-items: center; font-size: 12px; }
  .bar div { height: 6px; background: var(--well); border-radius: 3px; overflow: hidden; }
  .bar div i { display: block; height: 100%; background: var(--accent); }
  .bar div i.hot { background: var(--danger); }
</style>
