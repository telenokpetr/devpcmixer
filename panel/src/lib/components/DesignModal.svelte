<script lang="ts">
  import { design, SCHEMES, ACCENTS } from '../design.svelte'

  let { onclose, embedded = false }: { onclose: () => void; embedded?: boolean } = $props()

  const d = $derived(design.value)
  const ZOOMS = [{ v: 0.9, label: 'Компактный' }, { v: 1, label: 'Обычный' }, { v: 1.12, label: 'Крупный' }]
</script>

<div class="overlay" class:embedded role="presentation" onclick={() => { if (!embedded) onclose() }}>
  <div class="modal" role={embedded ? "region" : "dialog"} aria-modal={embedded ? undefined : true} aria-label="Оформление" tabindex="-1" onclick={e => e.stopPropagation()} onkeydown={e => e.key === 'Escape' && onclose()}>
    <header>
      <h2>Оформление</h2>
      <button type="button" class="x" onclick={onclose} aria-label="Закрыть">✕</button>
    </header>
    <p class="muted small">Настройки хранятся на этом устройстве: у телефона и планшета они могут быть разными.</p>

    <section>
      <div class="caps">Тема</div>
      <div class="schemes">
        {#each SCHEMES as s}
          <button type="button" class="scheme" class:on={d.scheme === s.id} onclick={() => design.update({ scheme: s.id })} aria-pressed={d.scheme === s.id}>
            <span class="preview" class:fader-preview={s.id === 'sliders'} style:background={s.bg} style:border-color={s.panel}>
              <span class="bar" style:background={s.panel}></span>
              {#if s.id === 'sliders'}
                <span class="mini-fader" style="--mini-color:#39d4df;--mini-position:25%;left:20%"></span>
                <span class="mini-fader" style="--mini-color:#b279fa;--mini-position:60%;left:48%"></span>
                <span class="mini-fader" style="--mini-color:#f4bf45;--mini-position:40%;left:76%"></span>
              {:else}
                <span class="dot" style:background={s.accent}></span>
              {/if}
            </span>
            <span>{s.name}</span>
          </button>
        {/each}
      </div>
      {#if d.scheme === 'sliders'}
        <p class="muted small theme-note">Фейдеры во всей панели: каналы, приложения, устройства, эффекты микрофона и мониторы.</p>
      {/if}
    </section>

    <section>
      <div class="caps">Акцентный цвет</div>
      <div class="accents">
        <button type="button" class="swatch auto" class:on={d.accent === ''} onclick={() => design.update({ accent: '' })} aria-label="Цвет темы" title="Цвет темы">A</button>
        {#each ACCENTS as c}
          <button type="button" class="swatch" class:on={d.accent.toLowerCase() === c.toLowerCase()} style:background={c} onclick={() => design.update({ accent: c })} aria-label="Акцент {c}"></button>
        {/each}
        <input type="color" value={d.accent || '#7C47F6'} oninput={e => design.update({ accent: (e.target as HTMLInputElement).value })} aria-label="Свой цвет" />
      </div>
    </section>

    <section>
      <div class="caps">Размер интерфейса</div>
      <div class="row">
        {#each ZOOMS as z}
          <button type="button" class="opt" class:on={d.zoom === z.v} onclick={() => design.update({ zoom: z.v })}>{z.label}</button>
        {/each}
      </div>
    </section>

    <section>
      <div class="caps">Профили</div>
      <label class="check"><input type="checkbox" checked={design.perProfile} onchange={e => design.setPerProfile((e.target as HTMLInputElement).checked)} /> Своё оформление и раскладка для каждого профиля (на этом устройстве)</label>
    </section>

    <section>
      <div class="caps">Главный экран</div>
      <label class="check"><input type="checkbox" checked={d.showQuickMix} onchange={e => design.update({ showQuickMix: (e.target as HTMLInputElement).checked })} /> Быстрый микс: основной звук, микрофон, системные звуки</label>
      <label class="check"><input type="checkbox" checked={d.showApps} onchange={e => design.update({ showApps: (e.target as HTMLInputElement).checked })} /> Приложения со своими ползунками</label>
      <label class="check"><input type="checkbox" checked={d.animatedBg} onchange={e => design.update({ animatedBg: (e.target as HTMLInputElement).checked })} /> Анимированный фон тем (шестерни, звёзды, частицы)</label>
      <label class="check"><input type="checkbox" checked={d.showMetrics} onchange={e => design.update({ showMetrics: (e.target as HTMLInputElement).checked })} /> Показатели ПК: загрузка CPU и GPU, память, сеть</label>
      <label class="check"><input type="checkbox" checked={d.showDevices} onchange={e => design.update({ showDevices: (e.target as HTMLInputElement).checked })} /> Другие устройства вывода</label>
      <label class="check"><input type="checkbox" checked={d.showClock} onchange={e => design.update({ showClock: (e.target as HTMLInputElement).checked })} /> Часы и виджеты: скелетон, Nixie, будильник, таймер, погода, факт дня</label>
      <div class="caps">Заставка и циферблат</div>
      <label class="check">Часы заставки
        <select value={d.saverStyle} onchange={e => design.update({ saverStyle: (e.target as HTMLSelectElement).value as 'classic' | 'steampunk' | 'theme' })}>
          <option value="theme">Из темы: скелетон или G-Shock</option>
          <option value="steampunk">Steampunk: латунь, римские цифры</option>
          <option value="classic">Классика: точки и стрелки</option>
        </select>
      </label>
      <label class="check"><input type="checkbox" checked={d.saverMode === 'gears'} onchange={e => design.update({ saverMode: (e.target as HTMLInputElement).checked ? 'gears' : 'center' })} /> Режим «часы + шестерни»</label>
      <label class="check"><input type="checkbox" checked={d.saverDim} onchange={e => design.update({ saverDim: (e.target as HTMLInputElement).checked })} /> Затемнять заставку через минуту</label>
      <label class="check"><input type="checkbox" checked={d.numerals === 'arabic'} onchange={e => design.update({ numerals: (e.target as HTMLInputElement).checked ? 'arabic' : 'roman' })} /> Арабские цифры на циферблате (иначе римские)</label>
    </section>

    <footer>
      <button type="button" onclick={() => design.reset()}>Сбросить</button>
      <button type="button" class="primary" onclick={onclose}>Готово</button>
    </footer>
  </div>
</div>

<style>
  .overlay { position: fixed; inset: 0; background: rgba(0, 0, 0, 0.7); backdrop-filter: blur(4px); display: flex; align-items: center; justify-content: center; z-index: 1000; padding: 16px; }
  .modal { background: var(--panel); border: 1px solid var(--line); border-radius: var(--radius); width: 100%; max-width: 460px; max-height: 90vh; overflow: auto; padding: 18px; display: flex; flex-direction: column; gap: 14px; }
  header { display: flex; align-items: center; justify-content: space-between; }
  h2 { margin: 0; font-size: 20px; font-weight: 500; }
  .x { border: 0; background: transparent; font-size: 18px; padding: 4px 8px; }
  .small { font-size: 13px; }
  section { display: flex; flex-direction: column; gap: 8px; }
  .schemes { display: grid; grid-template-columns: repeat(4, 1fr); gap: 8px; }
  .scheme { display: flex; flex-direction: column; align-items: center; gap: 6px; padding: 8px 4px; font-size: 12px; background: transparent; }
  .scheme.on { border-color: var(--accent); background: rgba(var(--accent-rgb), 0.12); }
  .preview { width: 100%; height: 44px; border-radius: 8px; border: 2px solid; position: relative; overflow: hidden; }
  .preview .bar { position: absolute; left: 6px; right: 6px; top: 6px; height: 10px; border-radius: 4px; }
  .preview .dot { position: absolute; left: 6px; bottom: 6px; width: 14px; height: 14px; border-radius: 50%; }
  .preview.fader-preview .bar { display: none; }
  .mini-fader { position: absolute; top: 5px; bottom: 5px; width: 3px; background: var(--mini-color); border-radius: 2px; }
  .mini-fader:after { content: ''; position: absolute; top: var(--mini-position); left: -5px; width: 13px; height: 7px; background: #eeeadd; border-radius: 2px; box-shadow: 0 1px 2px #0008; }
  .theme-note { margin: 0; line-height: 1.5; }
  .accents { display: flex; flex-wrap: wrap; gap: 8px; align-items: center; }
  .swatch { width: 34px; height: 34px; border-radius: 50%; padding: 0; border: 2px solid transparent; }
  .swatch.on { border-color: var(--fg); }
  .swatch.auto { background: var(--panel-2); font-weight: 700; font-size: 13px; }
  input[type='color'] { width: 44px; height: 34px; padding: 2px; border-radius: 8px; }
  .row { display: flex; gap: 8px; }
  .opt { flex: 1; font-size: 13px; padding: 8px 6px; }
  .opt.on { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
  .check { display: flex; gap: 10px; align-items: flex-start; font-size: 14px; }
  .check input { width: 20px; height: 20px; margin: 1px 0 0; flex-shrink: 0; }
  footer { display: flex; justify-content: space-between; gap: 8px; }
  .primary { background: var(--accent); border-color: var(--accent); color: var(--on-accent); font-weight: 600; }
</style>
