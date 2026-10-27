<script lang="ts">
  import { onMount } from 'svelte'
  import { client } from '../client.svelte'
  import { ui, type SettingsSection } from '../ui.svelte'
  import { saverPreferences } from '../saverPreferences.svelte'
  import { spokenClock } from '../spokenClock.svelte'
  import { deviceRadio } from '../radio.svelte'
  import ClockVoice from './ClockVoice.svelte'
  import AssistantTest from './AssistantTest.svelte'
  import DesignModal from './DesignModal.svelte'
  import DeviceSelectorModal from './DeviceSelectorModal.svelte'
  import ProfileManagerModal from './ProfileManagerModal.svelte'
  import ObsModal from './ObsModal.svelte'
  import PairInfoModal from './PairInfoModal.svelte'
  import MicFx from './MicFx.svelte'
  import Monitors from './Monitors.svelte'
  import Tools from './Tools.svelte'
  import SchedulePlanner from './SchedulePlanner.svelte'
  const sections: [SettingsSection, string, string][] = [
    ['general','Основное','ПК-агент'],['audio','Звук и устройства','ПК-агент'],['mic','Микрофон','ПК-агент'],['monitors','Мониторы','ПК-агент'],
    ['clock','Часы и заставка','Устройство / ПК'],['voice','Голос и языки','Это устройство'],['weather','Погода','ПК-агент'],
    ['radio','Радио','Это устройство'],['keys','Клавиши и действия','ПК-агент'],['design','Оформление','Это устройство'],
    ['profiles','Профили и страницы','Профиль'],['obs','OBS Studio','ПК-агент'],['connect','Подключение','ПК-агент'],['assistant','Голосовой помощник','ПК-агент'],['schedule','Планировщик','ПК-агент'],
  ]
  const current = $derived(sections.find(s => s[0] === ui.settingsSection) ?? sections[0])
  const local = $derived(saverPreferences.value)
  let weatherDraft = $state(client.settings ? { ...client.settings.weather } : null)
  let name = $state(client.agentName), autoStart = $state(client.settings?.autoStart ?? false)
  let internetHost=$state(client.settings?.internet?.providerHost ?? 'speedtest.saratov.ertelecom.ru')
  let internetAuto=$state(client.settings?.internet?.automatic ?? true)
  $effect(()=>{if(client.settings?.internet){internetHost=client.settings.internet.providerHost;internetAuto=client.settings.internet.automatic}})
  let synced = $state(false)
  $effect(() => { if (client.settings && !synced) { weatherDraft = { ...client.settings.weather }; name=client.settings.agentName; autoStart=client.settings.autoStart; synced=true } })
  let schedule = $state({ ...deviceRadio.state.schedule })
  const radioStations: [string, string][] = window.DeckPanelRadio?.stations ?? [['sputnik', 'Sputnik']]
  let radioError = $state(''), submitted = $state(false)
  const updated = $derived(client.weather?.updatedAt ? new Date(client.weather.updatedAt).toLocaleTimeString() : 'Нет данных')
  // Состояние помощника: «на связи», если он выходил на связь меньше 45 секунд назад
  let tick = $state(Date.now())
  const assistantOnline = $derived(!!client.assistant && client.assistant.ageSeconds >= 0 && client.assistant.ageSeconds + (tick - client.assistantAt) / 1000 < 45)
  const kindLabel: Record<string, string> = { heard: 'Услышал', said: 'Ответил', command: 'Команда', error: 'Ошибка', status: 'Статус' }
  const assistantEntries = $derived([...(client.assistant?.entries ?? [])].reverse())
  onMount(() => { client.requestSettings(); const timer = setInterval(() => { tick = Date.now() }, 5000); return () => clearInterval(timer) })
  const leave = () => ui.setView('deck')
  function saveRadio() { radioError = deviceRadio.configure({ ...schedule }) ? '' : 'Проверьте время: ЧЧ:ММ. Начало и окончание должны различаться.' }
  function saveWeather() { if (weatherDraft) { client.saveSettings('weather', { ...weatherDraft }); submitted=true } }
</script>

<section class="settings-view" aria-label="Настройки панели">
  <header class="settings-heading"><div><h1>Настройки</h1><p>Все параметры панели в одном месте</p></div><button type="button" onclick={leave}>← Микшер</button></header>
  <div class="settings-layout">
    <nav class="settings-categories" aria-label="Разделы настроек">
      {#each sections as section}<button type="button" class:active={ui.settingsSection===section[0]} aria-current={ui.settingsSection===section[0]?'page':undefined} onclick={() => { ui.settingsSection=section[0] }}>{section[1]}</button>{/each}
    </nav>
    <div class="settings-content">
      <div class="section-heading"><h2>{current[1]}</h2><span class="scope">{current[2]}</span></div>
      {#if ui.settingsSection==='general'}
        <form class="settings-card" onsubmit={e => { e.preventDefault(); client.saveSettings('general',{agentName:name,autoStart}) }}>
          <h3>Приложение на ПК</h3><label>Название ПК<input bind:value={name} maxlength="80" required /></label>
          <label class="check"><input type="checkbox" bind:checked={autoStart} /> Запускать DeckPanel при входе в Windows</label>
          <p>Закрытие окна панели оставляет агент в трее. Полный выход — через его значок.</p>
          <button type="submit" disabled={!client.settings}>Сохранить параметры ПК</button>
        </form>
        {#if client.settings?.alerts}
          <article class="settings-card"><h3>Предупреждения на планшете</h3>
            {#each [['overheat', 'Перегрев процессора и видеокарты'], ['memory', 'Мало оперативной памяти (выше 95%)'], ['disk', 'Диск C почти заполнен'], ['update', 'Доступно обновление DeckPanel']] as item}
              <label class="check"><input type="checkbox" checked={client.settings.alerts[item[0] as 'overheat']} onchange={e => client.saveSettings('alerts', { ...client.settings!.alerts, [item[0]]: e.currentTarget.checked })} /> {item[1]}</label>
            {/each}
            <p>Напоминания Фродо и событий календаря приходят всегда.</p>
          </article>
        {/if}
        <article class="settings-card"><h3>Версия и обновления</h3><p>DeckPanel {client.update?.current ?? client.agentVersion}. {client.update?.status ?? ''}</p><button onclick={() => client.updateCheck()}>Проверить обновления</button><a href="/help.html" target="_blank" rel="noopener">Руководство пользователя</a></article>
      {:else if ui.settingsSection==='audio'}
        <DeviceSelectorModal embedded onclose={leave} />
        {#if client.defaultDevice?.volumeSource==='sinilink'}<p class="settings-note">MAIN связан с аппаратной громкостью Sinilink/XinYi. Физическая крутилка синхронизируется с панелью.</p>{/if}
      {:else if ui.settingsSection==='mic'}<MicFx />
      {:else if ui.settingsSection==='monitors'}<Monitors settings />
      {:else if ui.settingsSection==='keys'}<Tools settings />
      {:else if ui.settingsSection==='design'}<DesignModal embedded onclose={leave} />
      {:else if ui.settingsSection==='profiles'}<ProfileManagerModal embedded onclose={leave} />
      {:else if ui.settingsSection==='obs'}<ObsModal embedded onclose={leave} />
      {:else if ui.settingsSection==='connect'}
        <form class="settings-card" onsubmit={e=>{e.preventDefault();client.saveSettings('internet',{automatic:internetAuto,providerHost:internetHost})}}>
          <h3>Проверка интернета</h3><label class="check"><input type="checkbox" bind:checked={internetAuto}> Проверять каждый час</label>
          <label>Сервер провайдера для пинга<input bind:value={internetHost} maxlength="253" required placeholder="speedtest.saratov.ertelecom.ru"></label>
          <p>Значок находится в левом верхнем углу часов. Проверка выполняется на ПК: пинг Google DNS 8.8.8.8 и выбранного сервера, оценка скачивания с dl.google.com. До 8 МБ за проверку, файл не сохраняется.</p>
          <div class="button-row"><button type="submit">Сохранить проверку интернета</button><button type="button" disabled={client.internet?.busy} onclick={()=>client.checkInternet()}>{client.internet?.busy?'Проверка…':'Проверить сейчас'}</button></div>
          {#if client.internet?.report}<p>Google: {client.internet.report.googlePingMs ?? '—'} мс · Провайдер: {client.internet.report.providerPingMs ?? '—'} мс · Скачивание: {client.internet.report.downloadMbps ?? '—'} Мбит/с</p>{/if}
        </form><PairInfoModal embedded onclose={leave} />
      {:else if ui.settingsSection==='voice'}
        <article class="settings-card"><h3>Тест голосового помощника</h3><AssistantTest /><p>Фраза выполняется так же, как команда от Ирины (например, «громкость игры тридцать»), ответ показывается и озвучивается.</p></article>
        <article class="settings-card"><h3>Почасовая озвучка</h3><ClockVoice /><p>Местное время каждый час ровно с 08:00 до 22:00. Английский и испанский чередуются по чётности часа и меняются местами каждый день.</p><p>В 08:00 и 20:00 после времени — прогноз погоды. Скорость речи уменьшена.</p><p>После открытия страницы разрешите звук нажатием кнопки. Расписание действует, пока страница открыта.</p>{#if spokenClock.state.error}<p class="error" role="status">{spokenClock.state.error}</p>{/if}</article>
      {:else if ui.settingsSection==='radio'}
        <form class="settings-card" onsubmit={e=>{e.preventDefault();saveRadio()}}><h3>Радио Sputnik</h3><button type="button" onclick={()=>deviceRadio.toggle()} aria-pressed={deviceRadio.state.wanted}>{deviceRadio.state.wanted?'Остановить радио':'Включить радио'}</button><p role="status">{deviceRadio.state.error || (deviceRadio.state.playing?'В эфире':deviceRadio.state.waiting?'Подключение к эфиру…':'Звук на этом устройстве')}</p>
          <label>Станция<select bind:value={schedule.station}>{#each radioStations as st}<option value={st[0]}>{st[1]}</option>{/each}</select></label>
          <label class="check"><input type="checkbox" bind:checked={schedule.enabled} /> Включать ежедневно</label>
          <label>Время включения<input type="time" bind:value={schedule.start} required /></label>
          <p>Радио играет один час с этого времени и потом выключается.</p>
          <button type="submit">Сохранить и разрешить звук</button>{#if radioError}<p class="error" role="status">{radioError}</p>{/if}<p>Местное время устройства. После перезапуска страницы нужен жест для разрешения звука. Во время доклада часов эфир приостанавливается.</p>
        </form>
      {:else if ui.settingsSection==='weather'}
        {#if weatherDraft}<form class="settings-card weather-settings" onsubmit={e=>{e.preventDefault();saveWeather()}}><h3>Прогноз погоды</h3><label class="check"><input type="checkbox" bind:checked={weatherDraft.enabled} /> Загружать прогноз</label><label>Город<input bind:value={weatherDraft.city} maxlength="80" required /></label><div class="field-pair"><label>Широта<input type="number" min="-90" max="90" step="any" bind:value={weatherDraft.latitude} required /></label><label>Долгота<input type="number" min="-180" max="180" step="any" bind:value={weatherDraft.longitude} required /></label></div><label>Источник<select bind:value={weatherDraft.provider}><option value="auto">Автоматически: RP5 для Саратова</option><option value="rp5">RP5</option><option value="open-meteo">Open-Meteo</option></select></label><label>Страница RP5<input type="url" bind:value={weatherDraft.rp5Url} required /></label><label>Обновлять каждые, минут<input type="number" min="5" max="180" bind:value={weatherDraft.refreshMinutes} required /></label><p>Изменения затрагивают погоду на всех подключённых устройствах. Последняя загрузка: {updated}.</p><button type="submit">Сохранить и обновить погоду</button>{#if submitted}<p role="status">Запрос отправлен агенту. Источник и время результата: {client.weather?.source ?? 'Нет данных'}, {updated}.</p>{/if}</form>{:else}<p>Для настройки погоды установите агент 0.3.15 или новее.</p>{/if}
      {:else if ui.settingsSection==='schedule'}
        <SchedulePlanner />
      {:else if ui.settingsSection==='assistant'}
        <article class="settings-card">
          <div class="card-heading"><h3>Состояние</h3><span class="assistant-badge" class:on={assistantOnline}>{assistantOnline ? 'на связи' : client.assistant?.everSeen ? 'не отвечает' : 'ещё не выходил на связь'}</span></div>
          {#if client.assistant && Object.keys(client.assistant.info).length}
            <dl class="assistant-info">{#each Object.entries(client.assistant.info) as [key, value]}<dt>{key}</dt><dd>{value}</dd>{/each}</dl>
          {:else}<p>Запустите Ирину (start-frodo.bat) и подключите её к DeckPanel: python pair-deckpanel.py &lt;PIN&gt; 127.0.0.1:4780.</p>{/if}
        </article>
        <article class="settings-card">
          <div class="card-heading"><h3>Журнал общения</h3><span class="scope">последние {assistantEntries.length}</span></div>
          {#if assistantEntries.length}
            <ul class="assistant-log">{#each assistantEntries as entry}<li class={entry.kind}><time>{new Date(entry.at).toLocaleTimeString()}</time><b>{kindLabel[entry.kind] ?? entry.kind}</b><span>{entry.text}</span></li>{/each}</ul>
          {:else}<p>Пока пусто: скажите «Фродо, привет».</p>{/if}
        </article>
      {:else if ui.settingsSection==='clock'}
        <article class="settings-card"><div class="card-heading"><h3>В браузере и на планшете</h3><span class="scope">Это устройство</span></div><label class="check"><input type="checkbox" checked={local.automatic} onchange={e=>saverPreferences.update({automatic:e.currentTarget.checked})} /> Показывать часы после бездействия</label><label>Задержка<select aria-label="Задержка" value={String(local.delaySeconds)} onchange={e=>saverPreferences.update({delaySeconds:Number(e.currentTarget.value)})}><option value="30">30 секунд</option><option value="60">1 минута</option><option value="180">3 минуты</option><option value="300">5 минут</option><option value="600">10 минут</option><option value="1800">30 минут</option></select></label><label class="check"><input type="checkbox" checked={local.locked} onchange={e=>saverPreferences.update({locked:e.currentTarget.checked})} /> Закреплять часы до нажатия замка в основной панели</label><button type="button" onclick={()=>ui.saverActive=true}>Предпросмотр часов</button><p>Изменения сохраняются в этом браузере. Погода и показатели ПК приходят от агента.</p></article>
        <article class="settings-card"><div class="card-heading"><h3>Заставка Windows</h3><span class="scope">ПК-агент</span></div>
        {#if client.settings}<label class="check"><input type="checkbox" checked={client.settings.screensaver.allMonitors} onchange={e=>client.saveSettings('screensaver',{...client.settings!.screensaver,allMonitors:e.currentTarget.checked})} /> Показывать на всех мониторах</label>
        {#each [['showWeather','Погода'],['showSystem','Показатели ПК'],['showAudio','Стрелочный прибор']] as item}<label class="check"><input type="checkbox" checked={client.settings.screensaver[item[0] as 'showWeather'|'showSystem'|'showAudio']} onchange={e=>client.saveSettings('screensaver',{...client.settings!.screensaver,[item[0]]:e.currentTarget.checked})} /> {item[1]}</label>{/each}{/if}
        <div class="button-row"><button type="button" disabled={!client.settings?.windowsSaverAvailable} onclick={()=>client.screensaverAction('preview')}>Предпросмотр Windows</button><button type="button" disabled={!client.settings?.windowsSaverAvailable} onclick={()=>client.screensaverAction('windows_settings')}>Выбрать заставкой Windows</button></div><p>После установки 0.3.16 в списке заставок Windows появляется DeckPanel. Откройте панель через localhost на этом ПК и нажмите «Выбрать заставкой Windows». Ожидание и защита паролем задаются в системном окне Windows. Заставка закрывается движением мыши или клавишей; Main только показывает громкость, радио и голос повторно не запускаются.</p></article>
      {/if}
      {#if client.lastError}<p class="error" role="status">{client.lastError}</p>{/if}
    </div>
  </div>
</section>

<style>
  .settings-view{width:100%;max-width:1400px;margin:0 auto;padding:24px;min-width:0}.settings-heading,.section-heading,.card-heading{display:flex;justify-content:space-between;align-items:center;gap:16px}.settings-heading{margin-bottom:24px}h1{font-size:27px;margin:0}h2{font-size:19px;margin:0}h3{margin:0;font-size:16px}p{margin:0;color:var(--fg-muted);line-height:1.6;font-size:13px}.settings-layout{display:grid;grid-template-columns:200px minmax(0,1fr);gap:24px}.settings-categories{display:flex;flex-direction:column;gap:4px;align-self:start;position:sticky;top:18px}.settings-categories button{text-align:left;color:var(--fg-muted);background:transparent;border:1px solid transparent;min-height:44px;padding:10px 12px}.settings-categories button.active{background:var(--panel);border-color:var(--line);box-shadow:inset 3px 0 #f0525c;color:var(--fg)}.settings-content{display:flex;flex-direction:column;gap:16px;min-width:0}.scope{padding:4px 7px;border:1px solid var(--line);border-radius:5px;font-size:10px;color:var(--fg-muted);white-space:nowrap}.settings-card{display:flex;flex-direction:column;gap:16px;border:1px solid var(--line);border-radius:12px;background:var(--panel);padding:20px}.settings-card label{display:flex;flex-direction:column;gap:6px;font-size:13px}.settings-card label.check{flex-direction:row;align-items:center;gap:10px}.check input{width:20px;height:20px;flex-shrink:0;accent-color:#f0525c}.settings-card input:not([type=checkbox]),select{width:100%;min-width:0;border:1px solid var(--line);background:var(--well);color:var(--fg);padding:10px;border-radius:7px}.settings-card button{align-self:start}.field-pair{display:grid;grid-template-columns:1fr 1fr;gap:12px}.button-row{display:flex;gap:10px;flex-wrap:wrap}.error{color:#ff9a9e}.settings-note{padding:16px}.settings-content :global(.overlay.embedded){position:static;display:block;background:none;backdrop-filter:none;padding:0;z-index:auto}.settings-content :global(.embedded .modal){width:100%;max-width:none;max-height:none;background:var(--panel);overflow:visible;margin:0;box-shadow:none}.settings-content :global(.embedded .modal .x),.settings-content :global(.embedded .modal .close-btn),.settings-content :global(.embedded .modal .close-action-btn){display:none}.settings-content :global(.micfx),.settings-content :global(.tools),.settings-content :global(.monitors-view){max-width:none;width:100%;margin:0;padding:0}.settings-content :global(.micfx){display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:14px}.settings-content :global(.micfx>article:first-child){grid-column:1/-1}.settings-content :global(.micfx .card){margin:0;min-width:0}.settings-content :global(.micfx .slider){grid-template-columns:70px minmax(0,1fr) 55px}.settings-content :global(.embedded .modal footer){padding-top:12px}
  @media(max-width:1000px){.settings-content :global(.micfx){grid-template-columns:1fr}.settings-layout{grid-template-columns:170px minmax(0,1fr);gap:16px}}@media(max-width:720px){.settings-view{padding:16px 12px}.settings-layout{display:block}.settings-categories{position:static;flex-direction:row;overflow-x:auto;margin-bottom:16px;padding-bottom:6px}.settings-categories button{flex-shrink:0}.settings-heading{margin-bottom:16px}h1{font-size:23px}.settings-card{padding:16px}.scope{white-space:normal}.section-heading{align-items:start}}
  .assistant-badge{padding:3px 12px;border-radius:12px;border:1px solid var(--line);color:var(--fg-muted);font-size:13px}.assistant-badge.on{color:var(--ok);border-color:var(--ok)}
  .assistant-info{display:grid;grid-template-columns:max-content 1fr;gap:6px 16px;margin:8px 0 0}.assistant-info dt{color:var(--fg-muted)}.assistant-info dd{margin:0}
  .assistant-log{list-style:none;margin:8px 0 0;padding:0;max-height:480px;overflow-y:auto}.assistant-log li{display:grid;grid-template-columns:78px 90px 1fr;gap:10px;padding:7px 0;border-top:1px solid var(--line)}
  .assistant-log time{color:var(--fg-muted);font-variant-numeric:tabular-nums}.assistant-log b{font-weight:600}.assistant-log li.error b,.assistant-log li.error span{color:#ff8b94}.assistant-log li.heard b{color:var(--accent-hi)}.assistant-log li.command b{color:var(--ok)}
</style>
