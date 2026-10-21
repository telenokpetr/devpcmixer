// Visual and interaction checks with an isolated mock agent; never controls the user's PC.
const { chromium } = require(process.env.DECKPANEL_PLAYWRIGHT || 'playwright');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const root = path.resolve(__dirname, '../..');
const web = path.join(root, 'agent/DeckPanel.Agent/wwwroot');
const out = path.join(root, 'docs/design');
const ids = ['game', 'chat', 'music', 'mic', 'system', 'aux'];
const channels = ids.map((id, i) => ({ id, creator: 72 - i * 7, audience: 58 + i * 3, available: true, creatorMuted: false, audienceMuted: false }));
const pageData = { id: 'page', name: 'Основная', tracks: ids.slice(0, 4).map((id, index) => ({ index, channel: id, name: id.toUpperCase(), icon: '', color: '' })), actions: ['OBS', 'Discord', 'Музыка', 'Сцена'].map((name, index) => ({ index, name, icon: '◇', actionType: 'media.play_pause', params: {} })) };
const messages = [
  {type:'internet',state:{automatic:true,providerHost:'speedtest.saratov.ertelecom.ru',busy:false,report:{checkedAt:new Date().toISOString(),providerHost:'speedtest.saratov.ertelecom.ru',googlePingMs:34,googleLossPercent:0,providerPingMs:5,providerLossPercent:0,downloadMbps:128,downloadBytes:8388608}}},
  {type:'settings',agentName:'DeckPanel',autoStart:false,windowsSaverAvailable:true,weather:{enabled:true,city:'Саратов',latitude:51.5336,longitude:46.0343,refreshMinutes:15,provider:'rp5',rp5Url:'https://rp5.ru/Погода_в_Саратове'},screensaver:{allMonitors:false,showWeather:true,showSystem:true,showAudio:true}},
  { type: 'welcome', paired: true, agent: { name: 'DeckPanel', version: '0.3.15' } },
  { type: 'snapshot', profiles: [{ id: 'profile', name: 'Стрим', pages: [pageData], activePageId: 'page' }], activeProfileId: 'profile', activePageId: 'page', channels: [] },
  { type: 'mixer', channels, apps: [{ process: 'music.exe', name: 'Плеер', channel: 'music', volume: 55, muted: false, active: true }], devices: [{ id: 'main', name: 'Колонки', flow: 'render', isDefault: true, volume: .7, muted: false }, { id: 'headphones', name: 'Наушники', flow: 'render', isDefault: false, volume: .5, muted: false }], activeMix: 'creator', link: false, muteAll: false },
  { type: 'monitors', monitors: [{ id: 'screen1', name: 'Основной монитор', isInternal: false, isOnline: true, brightness: 65, contrast: 50, supportedCapabilities: ['brightness', 'contrast'], inputs: [], activeInput: null, width: 1920, height: 1080, dim: 0 }], profiles: [] },
  { type: 'mic', config: { enabled: true, inputDeviceId: null, outputDeviceId: null, inputGainDb: 0, outputGainDb: 0, highPass: true, highPassHz: 80, denoise: {enabled: true, strength: .5}, gate: {enabled: true, thresholdDb: -45, attackMs: 1, holdMs: 100, releaseMs: 150, rangeDb: 60}, eq: {enabled: true, lowDb: 0, midDb: 0, midHz: 1000, midQ: 1, highDb: 0}, compressor: {enabled: true, thresholdDb: -20, ratio: 3, attackMs: 10, releaseMs: 100, kneeDb: 6, makeupDb: 0}, limiter: {enabled: true, ceilingDb: -1}, toAudience: true, audienceLevel: 1, preset: 'stream' }, status: {enabled: true, running: true, message: 'Работает'}, meters: {inputDb: -18, outputDb: -12, reductionDb: 3, gateOpen: true} },
  { type: 'action_descriptors', descriptors: [{type: 'launch', name: 'Запуск файла', category: 'Система', defaultIcon: '◇', parameters: [{name: 'target', label: 'Файл или команда', defaultValue: ''}]}, ...Array.from({length: 20}, (_, i) => ({type: `test.${i}`, name: `Действие с длинным названием для проверки переноса ${i}`, category: i % 2 ? 'Медиа' : 'Система', defaultIcon: '◇', parameters: []}))] },
  { type: 'weather', city: 'Саратов', temperature: 15, code: 3, condition: 'OVERCAST', windSpeed: 3.2, feelsLike: 12, humidity: 78, precipitation: .1, source: 'RP5', forecastAt: new Date().toISOString(), updatedAt: new Date().toISOString(), pressureMmHg: 773 },
  { type: 'metrics', t: Date.now(), v: {'cpu.load': 19, 'cpu.temp': 45, 'ram.used': 16.8, 'disk.activity': 8, 'disk.temp': 34}, cores: [] },
  { type: 'vu', levels: { master: 80, game: 62, chat: 23, music: 75, mic: 49 } }
];
const server = http.createServer((req, res) => {
  const pathname = new URL(req.url, 'http://localhost').pathname;
  // A connected legacy player may preload independently of our play-event shim.
  // Serve valid audio for that load, never a real external station in UI fixtures.
  if (pathname === '/api/radio/sputnik') {
    res.setHeader('Content-Type','audio/mpeg');
    res.end(fs.readFileSync(path.join(web,'speech/en/h12.mp3'))); return;
  }
  const file = path.join(web, pathname === '/' ? 'index.html' : pathname);
  if (!file.startsWith(web) || !fs.existsSync(file) || !fs.statSync(file).isFile()) { res.writeHead(404); res.end(); return; }
  res.setHeader('Content-Type', ({ '.html': 'text/html', '.js': 'application/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' })[path.extname(file)] || 'application/octet-stream');
  res.end(fs.readFileSync(file));
});
(async () => {
  await new Promise(r => server.listen(0, '127.0.0.1', r));
  const browser = await chromium.launch({ executablePath: 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
  try {
    for (const [name, width, height, url] of [['desktop', 1440, 1000, '/'], ['tablet', 1024, 768, '/'], ['phone', 390, 844, '/'], ['ipad', 1024, 768, '/lite.html'], ['home', 1024, 768, '/lite.html']]) {
      const lite = name === 'ipad' || name === 'home';
      const page = await browser.newPage({ viewport: { width, height }, deviceScaleFactor: name === 'tablet' ? 2 : 1, hasTouch: name === 'phone' || lite, userAgent: name === 'home' ? 'Mozilla/5.0 (iPad; CPU OS 9_3_5 like Mac OS X) AppleWebKit/601.1.46 Mobile/13G36' : undefined });
      await page.clock.install();
      if (name === 'home') await page.addInitScript(() => Object.defineProperty(navigator, 'standalone', {value:true}));
      const errors = [];
      page.on('pageerror', e => errors.push(e.message));
      await page.addInitScript(({ messages }) => {
        window.sentCommands = [];
        window.audioUnlockEvents = [];
        window.radioPlays = [];
        window.radioEvents = [];
        const nativeCreateElement=document.createElement.bind(document);
        document.createElement=function(tag,...args) {
          const el=nativeCreateElement(tag,...args);
          if(tag==='audio') {
            window.radioElement=el;
            for(const type of ['loadstart','emptied','abort','error','play','playing','pause','waiting']) el.addEventListener(type,()=>radioEvents.push({type,src:el.src,paused:el.paused,network:el.networkState,ready:el.readyState,error:el.error?.code}));
          }
          return el;
        };
        const testAudio = new WeakMap();
        const nativeMediaPlay = HTMLMediaElement.prototype.play, nativeMediaPause = HTMLMediaElement.prototype.pause, nativeMediaLoad = HTMLMediaElement.prototype.load;
        HTMLMediaElement.prototype.play = function() {
          if (/\/(api\/radio\/sputnik|radio-silence\.wav|voicerus|mono\.ts\.m3u8)$/.test(this.src)) {
            testAudio.set(this, false);
            Object.defineProperty(this,'paused',{configurable:true,get:()=>testAudio.get(this)});
            radioPlays.push({src:this.src,event:window.event?.type});
            queueMicrotask(()=>this.dispatchEvent(new Event('playing')));
            return Promise.resolve();
          }
          return nativeMediaPlay.call(this);
        };
        HTMLMediaElement.prototype.pause = function() { if(testAudio.has(this)) testAudio.set(this,true); else nativeMediaPause.call(this); };
        HTMLMediaElement.prototype.load = function() { if(!testAudio.has(this) && !/\/(api\/radio\/sputnik|radio-silence\.wav|voicerus|mono\.ts\.m3u8)$/.test(this.src)) nativeMediaLoad.call(this); };
        const nativeAudioStart = AudioBufferSourceNode.prototype.start;
        AudioBufferSourceNode.prototype.start = function(...args) {
          if (this.buffer?.length === 1) audioUnlockEvents.push(window.event?.type ?? null);
          return nativeAudioStart.apply(this,args);
        };
        window.fullCanvasCopies = new WeakMap(); window.gradientCount = 0;
        const nativeCopy = CanvasRenderingContext2D.prototype.drawImage;
        CanvasRenderingContext2D.prototype.drawImage = function(...args) {
          if (args.length === 3) fullCanvasCopies.set(this.canvas, (fullCanvasCopies.get(this.canvas) || 0) + 1);
          return nativeCopy.apply(this,args);
        };
        const nativeGradient = CanvasRenderingContext2D.prototype.createRadialGradient;
        CanvasRenderingContext2D.prototype.createRadialGradient = function(...args) { gradientCount++; return nativeGradient.apply(this,args); };
        window.emitMixer = patch => window.mockSocket.onmessage({data: JSON.stringify({...messages.find(m => m.type === 'mixer'), ...patch})});
        window.WebSocket = class {
          static OPEN = 1; readyState = 1;
          constructor() { window.mockSocket = this; setTimeout(() => this.onopen?.({}), 30); }
          send(raw) {
            const msg = JSON.parse(raw); window.sentCommands.push(msg);
            if (msg.type === 'hello') for (const m of messages) this.onmessage?.({ data: JSON.stringify(m) });
            if (msg.type === 'subscribe') for (const stream of msg.streams) { const sample=messages.find(m=>m.type===stream); if(sample) setTimeout(()=>this.onmessage?.({data:JSON.stringify(sample)}),30); }
          }
          close() { this.readyState = 3; }
          addEventListener() {}
        };
      }, { messages });
      if(!lite) await page.addInitScript(()=>{
        if(!localStorage.getItem('dp.radio.sputnik.schedule')) localStorage.setItem('dp.radio.sputnik.schedule',JSON.stringify({enabled:true,start:'09:15',stopEnabled:true,stop:'22:30'}));
      });
      await page.route('http://icecast-rian.cdnvideo.ru/voicerus',route=>route.fulfill({status:200,contentType:'audio/mpeg',body:fs.readFileSync(path.join(web,'speech/en/h12.mp3'))}));
      await page.route('http://live-rian.cdnvideo.ru/rian/rus-radio/tracks-a1/mono.ts.m3u8',route=>route.fulfill({status:200,contentType:'audio/mpeg',body:fs.readFileSync(path.join(web,'speech/en/h12.mp3'))}));
      await page.goto(`http://127.0.0.1:${server.address().port}${url}`);
      await page.waitForSelector(lite ? '#s-game' : '.fader');
      if (!lite) {
        assert.equal(await page.locator('html').getAttribute('data-theme'),'studio');
        if(name==='desktop') await page.screenshot({path:path.join(out,'studio-desktop.png'),fullPage:true});
        await page.getByRole('button',{name:'Настройки',exact:true}).click();
        await page.getByRole('button',{name:'Часы и заставка',exact:true}).click();
        await page.getByLabel('Задержка',{exact:true}).selectOption('180');
        assert.equal(await page.evaluate(()=>JSON.parse(localStorage.getItem('dp.saver.settings')).delaySeconds),180);
        assert.equal(await page.getByLabel('Задержка',{exact:true}).inputValue(),'180','selected delay remains visible after saving');
        await page.getByLabel('Задержка',{exact:true}).selectOption('60');
        await page.getByRole('button',{name:'Радио',exact:true}).click();
        assert.equal(await page.getByLabel('Время включения',{exact:true}).inputValue(),'09:15','existing radio schedule is preserved');
        assert.equal(await page.getByLabel('Время выключения',{exact:true}).inputValue(),'22:30');
        await page.getByRole('button',{name:'Погода',exact:true}).click();
        await page.getByLabel('Город',{exact:true}).fill('Саратов');
        await page.getByRole('button',{name:'Сохранить и обновить погоду',exact:true}).click();
        assert.ok(await page.evaluate(()=>sentCommands.some(c=>c.type==='settings_set'&&c.section==='weather'&&c.value.provider==='rp5')),'weather editor sends only the whitelisted settings section');
        for(const section of ['Основное','Звук и устройства','Микрофон','Мониторы','Часы и заставка','Голос и языки','Погода','Радио','Клавиши и действия','Профили и страницы','OBS Studio','Подключение']) {
          await page.getByRole('button',{name:section,exact:true}).click();
          assert.ok(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth+1),`${name}: settings ${section} overflow`);
          if(name==='desktop') await page.screenshot({path:path.join(out,`settings-live-${section}.png`),fullPage:true});
        }
        assert.deepEqual(errors,[],`${name}: settings errors`);
        await page.getByRole('button',{name:'Оформление',exact:true}).click();
        await page.getByRole('button',{name:'Stream Console',exact:true}).click();
        await page.getByRole('button',{name:'Готово',exact:true}).click();
        await page.waitForSelector('.encoder');
      }
      // Main is always the Windows default render endpoint, in both clients and both directions.
      const mainRange = page.getByRole('slider', {name:'Громкость основного звука', exact:true});
      assert.equal(await mainRange.inputValue(), '70');
      const mainBounds = await mainRange.boundingBox();
      const instrumentBounds = await page.locator(lite ? '#miniMeter' : '.instrument').boundingBox();
      assert.ok(mainBounds.y >= instrumentBounds.y + instrumentBounds.height && mainBounds.width > mainBounds.height, 'Main is a horizontal fader below the analog instrument');
      const stripIdentity = await page.evaluate(lite => {
        window.mainStrip = document.querySelector(lite ? '#s-game' : '.slot-wrapper');
        window.mainNode = document.querySelector('input[aria-label="Громкость основного звука"]');
        return !!window.mainStrip;
      }, lite);
      assert.ok(stripIdentity);
      await mainRange.fill('61');
      assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_device_volume' && c.deviceId === 'main' && c.value === 61)), 'Main writes the Windows endpoint');
      await page.evaluate(() => emitMixer({}));
      assert.equal(await mainRange.inputValue(), '61', 'old snapshot cannot reset Main');
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:.61,muted:false}]}));
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:.42,muted:true}]}));
      assert.equal(await mainRange.inputValue(), '42', 'hardware volume reaches Main');
      assert.equal(await page.getByRole('button',{name:'Включить основной звук',exact:true}).getAttribute('aria-pressed'), 'true');
      await page.getByRole('button',{name:'Включить основной звук',exact:true}).click();
      assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_device_volume' && c.deviceId === 'main' && c.muted === false)), 'Main mute controls the endpoint');
      await page.evaluate(() => emitMixer({devices:[{id:'headphones',name:'Другой выход',flow:'render',isDefault:true,volume:.39,muted:false}]}));
      assert.equal(await mainRange.inputValue(), '39', 'switching default uses its own volume');
      await mainRange.fill('40');
      await page.waitForTimeout(90);
      assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_device_volume' && c.deviceId === 'headphones' && c.value === 40)), 'Main follows the new endpoint');
      await page.evaluate(() => emitMixer({devices:[{id:'headphones',name:'Другой выход',flow:'render',isDefault:true,volume:.40,muted:false}]}));
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:.42,muted:false}]}));
      await page.evaluate(() => emitMixer({}));
      assert.equal(await mainRange.inputValue(), '70');
      assert.ok(await page.evaluate(lite => window.mainStrip === document.querySelector(lite ? '#s-game' : '.slot-wrapper') && window.mainNode === document.querySelector('input[aria-label="Громкость основного звука"]'), lite), 'endpoint updates keep static controls mounted');
      assert.equal(await page.evaluate(() => sentCommands.filter(c => c.type === 'set_volume' || c.type === 'set_app').length), 0, 'Main does not overwrite application or channel levels');
      await page.getByRole('button', {name:'Выбрать основной вывод ПК',exact:true}).click();
      await page.getByRole('combobox', {name:'Основной вывод ПК',exact:true}).selectOption('headphones');
      assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_default_device' && c.deviceId === 'headphones')), 'gear chooses the Windows default output');
      if(!lite) await page.getByRole('button',{name:'← Микшер',exact:true}).click();
      await page.evaluate(() => emitMixer({}));
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:8/30,muted:false,volumeAvailable:true,volumeSource:'sinilink'}]}));
      assert.equal(await mainRange.inputValue(), '27', 'Sinilink native level is displayed as a percentage');
      await mainRange.fill('61');
      await page.waitForTimeout(90);
      assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_device_volume' && c.deviceId === 'main' && c.value === 60)), 'Sinilink rounds to a real hardware step');
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:18/30,muted:false,volumeAvailable:true,volumeSource:'sinilink'}]}));
      assert.equal(await mainRange.inputValue(), '60', 'hardware step acknowledgement releases echo protection');
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:7/30,muted:false,volumeAvailable:true,volumeSource:'sinilink'}]}));
      assert.equal(await mainRange.inputValue(), '23', 'physical amplifier level reaches Main');
      await page.evaluate(() => emitMixer({devices:[{id:'main',name:'XinYi Stereo',flow:'render',isDefault:true,volume:7/30,muted:false,volumeAvailable:false,volumeSource:'sinilink'}]}));
      assert.ok(await mainRange.isDisabled(), 'a disconnected amplifier cannot silently control Windows volume');
      await page.evaluate(() => emitMixer({}));
      await page.screenshot({ path: path.join(out, `console-${name}.png`), fullPage: true });
      assert.deepEqual(errors, [], `${name}: browser errors`);
      assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), `${name}: horizontal page overflow`);
      if (!lite) {
        assert.equal(await page.evaluate(() => DeckPanelMeter.fps), 30, 'web instrument frame rate');
        assert.ok(await page.locator('.instrument canvas:not([data-meter-needle])').evaluate(el => el.width > 0 && Math.abs(el.width - Math.round(el.getBoundingClientRect().width * Math.min(devicePixelRatio, 2))) <= 1), 'meter canvas follows display pixel density');
        const meterBase = page.locator('.instrument canvas:not([data-meter-needle])');
        const baseCopies = await meterBase.evaluate(el => fullCanvasCopies.get(el));
        const gradientsBefore = await page.evaluate(() => gradientCount);
        const needleLayer = page.locator('.instrument canvas[data-meter-needle]');
        const needleBefore = await needleLayer.evaluate(el => el.toDataURL());
        await page.evaluate(() => {
          let n=0;
          window.testVu = setInterval(() => mockSocket.onmessage({data:JSON.stringify({type:'vu', levels:{master:n++ % 16 < 8 ? 95 : 40}})}),40);
        });
        await page.waitForTimeout(1300);
        await page.evaluate(() => clearInterval(window.testVu));
        assert.equal(await meterBase.evaluate(el => fullCanvasCopies.get(el)), baseCopies, 'playing audio does not copy the static housing again');
        assert.equal(await page.evaluate(() => gradientCount), gradientsBefore, 'playing audio creates no new gradients');
        assert.notEqual(await needleLayer.evaluate(el => el.toDataURL()), needleBefore, 'the independent needle layer moves');
        await page.evaluate(() => { for(let i=0;i<4;i++) mockSocket.onmessage({data:JSON.stringify({type:'vu',levels:{master:80}})}); });
        const knob = page.getByRole('slider', { name: 'Громкость GAME', exact: true });
        await knob.focus(); await page.keyboard.press('ArrowUp');
        assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_volume' && c.value === 74)), 'encoder keyboard control');
        // Slow/old agent echoes must not move the knob during or after a drag.
        const initial = Number(await knob.getAttribute('aria-valuenow'));
        const knobBox = await knob.boundingBox();
        await page.mouse.move(knobBox.x + knobBox.width / 2, knobBox.y + knobBox.height / 2);
        await page.mouse.down();
        await page.mouse.move(knobBox.x + knobBox.width / 2, knobBox.y + knobBox.height / 2 - 15);
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), initial + 10);
        await page.evaluate(() => emitMixer({}));
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), initial + 10, 'stale echo during drag');
        await page.mouse.up();
        await page.evaluate(() => emitMixer({}));
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), initial + 10, 'stale echo after release');
        const requested = initial + 10;
        await page.evaluate(value => emitMixer({channels: ['game','chat','music','mic','system','aux'].map((id,i) => ({id, creator: id === 'game' ? value : 72-i*7, audience:58+i*3, available:true, creatorMuted:false, audienceMuted:false}))}), requested);
        await page.evaluate(() => emitMixer({}));
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), 72, 'external changes resume after confirmation');
        // Overdrag at a limit must not create dead travel when reversing.
        await page.mouse.move(knobBox.x + knobBox.width/2, knobBox.y + knobBox.height/2);
        await page.mouse.down();
        await page.mouse.move(knobBox.x + knobBox.width/2, knobBox.y - 100);
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), 100);
        await page.mouse.move(knobBox.x + knobBox.width/2, knobBox.y - 97);
        assert.equal(Number(await knob.getAttribute('aria-valuenow')), 98, 'knob reverses immediately at 100%');
        await page.mouse.up();
        assert.equal(await page.locator('.slot-wrapper .mute svg').count(), 4, 'mute uses speaker icons');
        const appRange = page.getByRole('slider', {name:'Громкость Плеер', exact:true});
        await appRange.fill('83');
        await page.evaluate(() => emitMixer({}));
        assert.equal(await appRange.inputValue(), '83', 'application volume survives stale echo');
        await page.evaluate(() => emitMixer({apps:[{process:'music.exe',name:'Плеер',channel:'music',volume:83,muted:false,active:true,custom:true}]}));
        await page.evaluate(() => emitMixer({}));
        assert.equal(await appRange.inputValue(), '55', 'application echo releases protection');
        await page.locator('.actions .edit-trigger').first().click();
        const modal = page.getByRole('dialog');
        await modal.locator('.desc-card').first().waitFor();
        assert.ok(await modal.evaluate(el => el.scrollWidth <= el.clientWidth + 1), `${name}: modal horizontal overflow`);
        assert.ok(await modal.locator('.descriptors-grid').evaluateAll(nodes => nodes.every(el => el.scrollHeight <= el.clientHeight + 1 && el.scrollWidth <= el.clientWidth + 1)), `${name}: nested catalog scrollbars`);
        assert.ok(await modal.evaluate(el => { const r = el.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight + 1; }), `${name}: dialog exceeds viewport`);
        if (name === 'desktop') {
          await page.evaluate(() => document.documentElement.style.setProperty('--ui-zoom', '1.12'));
          assert.ok(await modal.evaluate(el => { const r = el.getBoundingClientRect(); return r.top >= 0 && r.bottom <= innerHeight + 1; }), 'large UI: dialog exceeds viewport');
          await page.evaluate(() => document.documentElement.style.setProperty('--ui-zoom', '1'));
        }
        await modal.screenshot({path: path.join(out, `action-editor-${name}.png`)});
        await modal.getByRole('button', {name: 'Запуск файла Система'}).click();
        await modal.getByRole('button', {name: 'Сохранить', exact: true}).waitFor({state:'visible'});
        await modal.getByRole('button', {name:'Отмена', exact:true}).click();
        await page.getByRole('button',{name:'Настройки',exact:true}).click();
        await page.getByRole('button', {name:'Оформление', exact:true}).click();
        await page.getByRole('button', {name:'Фейдеры', exact:true}).click();
        await page.getByRole('button', {name:'Готово', exact:true}).click();
        await page.waitForSelector('.slider-theme .fader');
        assert.equal(await page.locator('.encoder').count(), 0);
        const fader = page.getByRole('slider', {name:'Громкость GAME', exact:true});
        await fader.scrollIntoViewIfNeeded();
        const faderBox = await fader.boundingBox();
        const fx = faderBox.x + faderBox.width/2, fy = faderBox.y + faderBox.height/2;
        await page.mouse.move(fx,fy); await page.mouse.down();
        const ownedValue = await fader.getAttribute('aria-valuenow');
        await fader.dispatchEvent('pointermove', {pointerId:999, clientY:faderBox.y + faderBox.height, pointerType:'touch'});
        await fader.dispatchEvent('pointerup', {pointerId:999, pointerType:'touch'});
        assert.equal(await fader.getAttribute('aria-valuenow'), ownedValue, 'another finger cannot move or release this fader');
        await page.mouse.move(fx,fy-10);
        assert.ok(Number(await fader.getAttribute('aria-valuenow')) > Number(ownedValue), JSON.stringify({name, faderBox, ownedValue, after:await fader.getAttribute('aria-valuenow'), class:await fader.getAttribute('class')}));
        await page.mouse.up();
        await fader.focus(); await page.keyboard.press('End');
        assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_volume' && c.channel === 'game' && c.value === 100)), 'vertical fader command');
        const master = page.getByRole('slider', {name:'Громкость основного звука', exact:true});
        await master.fill('81');
        assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_device_volume' && c.value === 81)), 'master fader command');
        assert.equal(await master.evaluate(el => el.style.getPropertyValue('--fader-position')), '81%');
        await page.waitForFunction(() => document.querySelector('.instrument-foot b')?.textContent.includes('-12.0')); 
        await page.screenshot({path: path.join(out, `sliders-${name}.png`), fullPage: true});
        await page.reload();
        await page.waitForSelector('.slider-theme .fader');
        for (const tab of ['Приложения', 'Микрофон', 'Мониторы', 'Инструменты', 'Система']) {
          await page.getByRole('tab', { name: tab }).click();
          assert.deepEqual(errors, [], `${name}: ${tab}`);
          assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1), `${name}: ${tab} overflow`);
          if (tab === 'Приложения') {
            await page.getByRole('slider', {name:'Громкость Плеер', exact:true}).fill('61');
            assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_app' && c.volume === 61)), 'application fader command');
          }
          if (tab === 'Микрофон') {
            await page.getByRole('button',{name:'Настроить микрофон: усиление, эквалайзер и эффекты →',exact:true}).click();
            const gain = page.getByRole('slider', {name:'Вход', exact:true});
            assert.equal(await gain.evaluate(el => el.style.getPropertyValue('--fader-position')), '50%', 'negative scale: zero at center');
            await gain.fill('-12');
            assert.equal(await gain.evaluate(el => el.style.getPropertyValue('--fader-position')), '25%');
            assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'mic_config' && c.config.inputGainDb === -12)), 'mic effect fader command');
          }
          if (tab === 'Мониторы') {
            await page.getByRole('slider', {name:'Яркость Основной монитор', exact:true}).fill('80');
            assert.ok(await page.evaluate(() => sentCommands.some(c => c.type === 'set_brightness' && c.value === 80)), 'brightness fader command');
          }
          if (['Приложения', 'Микрофон', 'Мониторы'].includes(tab)) {
            assert.equal(await page.locator('.encoder').count(), 0, `${tab}: rotary control remained`);
            assert.ok(await page.locator('input[type=range]').evaluateAll(nodes => nodes.length > 0 && nodes.every(el => el.style.getPropertyValue('--fader-position') !== '' && getComputedStyle(el).appearance === 'none')), `${tab}: unstyled range`);
            if (name === 'desktop') await page.screenshot({path:path.join(out, `faders-${tab}.png`), fullPage:true});
          }
        }
        await page.getByRole('tab', {name:'Микшер', exact:true}).click();
        await page.getByRole('button',{name:'Настройки',exact:true}).click();
        await page.getByRole('button', {name:'Оформление', exact:true}).click();
        await page.getByRole('button', {name:'Stream Console', exact:true}).click();
        await page.getByRole('button', {name:'Готово', exact:true}).click();
        await page.waitForSelector('.encoder');
        assert.equal(await page.locator('input[type=range]:not([aria-label="Громкость основного звука"])').first().evaluate(el => getComputedStyle(el).appearance), 'none', 'all themes share the detailed horizontal faders');
      } else {
        assert.equal(await page.locator('#modes [data-clock-voice]').count(), 0, 'duplicate voice controls are removed from the Lite toolbar');
        await page.getByRole('button',{name:'Настройки панели',exact:true}).click();
        await page.locator('#liteSaverDelay').selectOption('180');
        assert.equal(await page.locator('#liteSaverDelay').inputValue(),'180');
        assert.equal(await page.evaluate(()=>JSON.parse(localStorage.getItem('dp.saver.settings')).delaySeconds),180,'Lite settings save on this device');
        await page.locator('#liteSaverDelay').selectOption('60');
        await page.getByRole('button',{name:'Закрыть настройки',exact:true}).click();
        const previous = page.getByRole('button', {name:'Предыдущие каналы', exact:true});
        const next = page.getByRole('button', {name:'Следующие каналы', exact:true});
        assert.ok(await previous.isDisabled());
        await next.tap();
        assert.equal(await page.locator('#bankLabel').textContent(), '2 / 2', 'touch advances exactly one channel page');
        assert.deepEqual(await page.locator('#strips > .strip').evaluateAll(nodes => nodes.map(el => el.id)), ['s-system','s-aux']);
        await page.evaluate(() => emitMixer({}));
        assert.equal(await page.locator('#bankLabel').textContent(), '2 / 2', 'agent refresh preserves the selected channel page');
        assert.ok(await next.isDisabled());
        await previous.tap();
        assert.equal(await page.locator('#bankLabel').textContent(), '1 / 2');
        await page.setViewportSize({width:390,height:844});
        assert.ok(await page.locator('#modes').evaluate(el => {
          const bounds=el.getBoundingClientRect(), mix=el.querySelector('#mixControls').getBoundingClientRect(), bank=el.querySelector('#bankControls').getBoundingClientRect();
          return mix.left>=bounds.left && mix.right<=bounds.right && bank.left>=bounds.left && bank.right<=bounds.right && bank.top>=mix.bottom;
        }), 'channel carousel and mix controls do not overlap on a narrow viewport');
        await next.tap(); await previous.tap();
        assert.equal(await page.locator('#bankLabel').textContent(), '1 / 2', 'narrow touch carousel works in both directions');
        await page.setViewportSize({width,height});
        assert.ok(await page.locator('.strip').evaluateAll(nodes => nodes.every(el => {
          const r = el.getBoundingClientRect();
          return [...el.querySelectorAll('.knob, button')].every(child => { const c = child.getBoundingClientRect(); return c.left >= r.left && c.right <= r.right + 1 && c.top >= r.top && c.bottom <= r.bottom + 1; });
        })), 'Lite knobs and mute buttons remain inside their cards');
        await page.evaluate(() => {
          window.stripMutations=0;
          window.stripObserver=new MutationObserver(records => stripMutations+=records.length);
          stripObserver.observe(document.getElementById('strips'),{subtree:true,attributes:true,characterData:true,childList:true});
          for(let i=0;i<50;i++) emitMixer({});
        });
        assert.equal(await page.evaluate(() => stripMutations),0,'identical mixer snapshots do not mutate control DOM');
        await page.evaluate(() => stripObserver.disconnect());
        await page.getByRole('button', {name:'Переключить тему'}).click();
        await page.waitForSelector('body[data-controls="sliders"]');
        await page.screenshot({path: path.join(out, 'sliders-ipad.png'), fullPage: true});
        assert.equal(await page.locator('#strips > .strip').count(), 6);
        assert.equal(await page.locator('#bankControls').isVisible(), false, 'single-page channels do not show a nonfunctional pager');
        assert.equal(await page.locator('#strips .fader-scale i').count(), 126, 'vertical Lite faders have static detailed scales');
        await page.locator('#saverBtn').click();
        await page.waitForTimeout(800);
        const clockFace = page.locator('[data-tile="analog"] canvas[data-clock-motion]');
        if (name === 'home') {
          assert.equal(await page.locator('body').getAttribute('data-legacy-home'), '1');
          assert.equal(await page.locator('#sbox').evaluate(el => getComputedStyle(el).transform), 'none', 'legacy home has no transformed canvas ancestor');
          assert.ok(await clockFace.evaluate(el => el.width <= Math.ceil(el.getBoundingClientRect().width)), 'legacy clock uses native pixel backing');
          assert.ok((await page.locator('#saverHealth').textContent()).startsWith('Lite 19 · Подключено'));
        }
        const beforeClock = await clockFace.evaluate(el => el.toDataURL());
        const staticDial = page.locator('[data-tile="analog"] canvas:not([data-clock-motion])');
        const beforeDial = await staticDial.evaluate(el => el.toDataURL());
        await page.evaluate(() => {
          let value = 50;
          window.vuLoad = setInterval(() => mockSocket.onmessage({ data: JSON.stringify({type:'vu', levels:{master: value++ % 50 + 50}}) }), 40);
        });
        await page.waitForTimeout(1300);
        const afterClock = await clockFace.evaluate(el => el.toDataURL());
        await page.evaluate(() => clearInterval(window.vuLoad));
        assert.notEqual(afterClock, beforeClock, 'seconds keep updating under continuous VU traffic');
        assert.equal(await staticDial.evaluate(el => el.toDataURL()), beforeDial, 'the dial remains untouched while seconds move');
        assert.equal(await page.locator('#modes').evaluate(el => getComputedStyle(el).display), 'none', 'covered controls are suspended during the clock');
        // Simulate a standalone WebKit restore that silently loses clock timeouts.
        await page.evaluate(() => {
          window.clockTimeout = window.setTimeout;
          window.setTimeout = function(fn, delay, ...args) {
            return clockTimeout(typeof fn === 'function' && fn.name === 'refreshSaverClock' ? () => {} : fn, delay, ...args);
          };
          dispatchEvent(new Event('pageshow'));
        });
        const beforeLostTimer = await clockFace.evaluate(el => el.toDataURL());
        await page.waitForTimeout(1300);
        assert.notEqual(await clockFace.evaluate(el => el.toDataURL()), beforeLostTimer, 'seconds recover with no clock timeout and no PC messages');
        await page.evaluate(() => { window.setTimeout = window.clockTimeout; dispatchEvent(new Event('pageshow')); });
        assert.deepEqual(errors, [], 'screensaver under VU traffic');
        assert.equal(await page.locator('#sbox .tile').count(), 3);
        assert.equal(await page.locator('[data-tile="time"], [data-tile="gpu"], [data-tile="cpu"]').count(), 0);
        for (const [orientation, width, height] of [['landscape',1024,768],['portrait',768,1024]]) {
          await page.setViewportSize({width,height});
          await page.screenshot({path:path.join(out, `saver-${orientation}.png`)});
        }
      }
      // Both panels open after the configured idle period; the full-panel clock stays locked.
      if (lite) {
        await page.keyboard.press('Escape');
        await page.locator('#saver').waitFor({state:'hidden'});
      } else {
        await page.getByRole('tab', {name:'Приложения', exact:true}).click();
      }
      await page.clock.pauseAt(await page.evaluate(() => Date.now() + 200));
      await page.mouse.move(8, 8);
      await page.clock.fastForward(59999);
      assert.equal(await page.locator(lite ? '#saver:not(.hide)' : 'iframe.idle-clock').count(), 0, `${name}: clock opened before one minute`);
      await page.clock.fastForward(1);
      if (!lite) {
        await page.locator('iframe.idle-clock').waitFor();
      }
      const idleFrame = lite ? null : page.frameLocator('iframe.idle-clock');
      const analog = idleFrame ? idleFrame.locator('[data-tile="analog"]') : page.locator('[data-tile="analog"]');
      await analog.waitFor({state:'visible'});
      const saverControls = idleFrame || page;
      const internetButton=saverControls.getByRole('button',{name:'Проверка интернета',exact:true});
      const internetBounds=await internetButton.boundingBox(), clockBounds=await analog.boundingBox();
      assert.ok(internetBounds.x>=clockBounds.x && internetBounds.x<clockBounds.x+clockBounds.width/3 && internetBounds.y<clockBounds.y+70,'internet is in the upper-left of the clock');
      if(lite)await internetButton.tap();else await internetButton.click();
      await saverControls.getByRole('region',{name:'Результат проверки интернета'}).waitFor({state:'visible'});
      assert.ok(await page.evaluate(()=>sentCommands.some(c=>c.type==='internet_check')),'clock icon requests a shared agent test');
      assert.equal(await saverControls.locator('#internetGoogle').textContent(),'34 мс');
      assert.equal(await saverControls.locator('#internetProvider').textContent(),'5 мс');
      await page.screenshot({path:path.join(out,`internet-live-${name}.png`)});
      if(lite)await saverControls.locator('#internetClose').tap();else await saverControls.locator('#internetClose').click();
      assert.ok(await analog.isVisible(),'internet controls keep the clock open');
      const toolsToggle = saverControls.locator('#clockToolsToggle');
      assert.equal(await toolsToggle.getAttribute('aria-expanded'),'false','clock controls begin collapsed');
      assert.equal(await saverControls.locator('#clockActions').isVisible(),false);
      assert.equal(await saverControls.locator('#clockActions button').count(),4,'one arrow reveals the four existing controls');
      await page.screenshot({path:path.join(out, `idle-${name}-collapsed.png`)});
      if (lite) await toolsToggle.tap(); else await toolsToggle.click();
      assert.equal(await toolsToggle.getAttribute('aria-expanded'),'true');
      const clockToggle = (idleFrame || page).locator('.clock-voice-controls [data-clock-voice="toggle"]');
      if (lite) {
        await clockToggle.tap();
        assert.equal(await page.evaluate(() => audioUnlockEvents.at(-1)), 'touchend', 'iOS voice unlock runs directly inside touchend');
      } else await clockToggle.click();
      const radioPlay = saverControls.locator('#radioToggle');
      const radioSettings = saverControls.getByRole('button',{name:'Расписание радио',exact:true});
      if (lite) await radioPlay.tap(); else await radioPlay.click();
      await saverControls.locator('#radioToggle[aria-pressed="true"]').waitFor({timeout:5000}).catch(async e=>{ console.error('Radio events',await page.evaluate(()=>radioEvents)); throw e; });
      await saverControls.locator('#radioStatus').getByText('Прямой эфир · звук на этом устройстве',{exact:true}).waitFor({state:'attached'});
      assert.ok(await analog.isVisible(),'radio playback does not dismiss the clock');
      const playsBeforeFold=await page.evaluate(()=>radioPlays.length);
      if (lite) await toolsToggle.tap(); else await toolsToggle.click();
      assert.equal(await saverControls.locator('#clockActions').isVisible(),false);
      assert.ok(await analog.isVisible(),'collapsing controls keeps the clock open');
      assert.equal(await page.evaluate(()=>radioPlays.length),playsBeforeFold,'collapsing controls does not restart the radio');
      if (lite) await toolsToggle.tap(); else await toolsToggle.click();
      if (lite) assert.equal(await page.evaluate(()=>radioPlays.at(-1).event),'touchend','radio starts synchronously from the iOS gesture');
      if (name === 'home') assert.equal(await page.evaluate(()=>radioPlays.at(-1).src),'http://icecast-rian.cdnvideo.ru/voicerus','iOS 9 Home Screen uses the direct MP3 confirmed smooth on the actual iPad');
      await radioSettings.click();
      if(lite) {
      const scheduleBounds=await saverControls.locator('#radioSchedule').boundingBox(), clockBounds=await analog.boundingBox();
      assert.ok(scheduleBounds.x>=clockBounds.x && scheduleBounds.y>=clockBounds.y && scheduleBounds.x+scheduleBounds.width<=clockBounds.x+clockBounds.width+1 && scheduleBounds.y+scheduleBounds.height<=clockBounds.y+clockBounds.height+1,'radio settings stay inside the clock after moving controls to the top');
      await saverControls.locator('#radioAuto').check();
      await saverControls.locator('#radioStart').fill('08:00');
      await saverControls.locator('#radioStopEnabled').check();
      await saverControls.locator('#radioStop').fill('22:00');
      const saveRadio=saverControls.getByRole('button',{name:'Сохранить и разрешить звук',exact:true});
      if(lite) await saveRadio.tap(); else await saveRadio.click();
      await saverControls.locator('#radioSchedule').waitFor({state:'hidden'});
      assert.ok(await analog.isVisible(),'radio schedule editing does not dismiss the clock');
      } else {
        await page.locator('iframe.idle-clock').waitFor({state:'hidden'});
        await page.getByLabel('Время включения',{exact:true}).fill('08:00');
        await page.getByLabel('Время выключения',{exact:true}).fill('22:00');
        await page.getByRole('button',{name:'Сохранить и разрешить звук',exact:true}).click();
        await page.getByRole('tab',{name:'Приложения',exact:true}).click();
        await page.getByRole('button',{name:'Включить заставку',exact:true}).click();
        await toolsToggle.click();
      }
      assert.equal(await page.evaluate(()=>JSON.parse(localStorage.getItem('dp.radio.sputnik.schedule')).start),'08:00');
      if(lite) await radioPlay.tap(); else await radioPlay.click();
      await saverControls.locator('#radioToggle[aria-pressed="false"]').waitFor();
      const radioBounds=await saverControls.locator('.clock-radio').boundingBox(), analogBounds=await analog.boundingBox();
      assert.ok(radioBounds.x>=analogBounds.x && radioBounds.x+radioBounds.width<=analogBounds.x+analogBounds.width+1,'radio stays inside the clock');
      const lockBounds=await saverControls.locator('.clock-unlock').boundingBox(), voiceBounds=await saverControls.locator('.clock-voice-controls').boundingBox();
      const radioButtonBounds=await radioPlay.boundingBox(), settingsBounds=await radioSettings.boundingBox();
      assert.ok(Math.abs(lockBounds.y-voiceBounds.y)<1 && Math.abs(lockBounds.x-radioButtonBounds.x)<1 && Math.abs(voiceBounds.x-settingsBounds.x)<1 && radioBounds.y>=lockBounds.y+lockBounds.height,'four controls form two aligned rows below the arrow');
      assert.ok(Math.abs(lockBounds.width-radioButtonBounds.width)<1 && Math.abs(lockBounds.height-radioButtonBounds.height)<1 && settingsBounds.x>=radioButtonBounds.x+radioButtonBounds.width && Math.abs(settingsBounds.y-radioButtonBounds.y)<1,'radio and settings use the same square buttons as the lock');
      assert.equal(await radioPlay.textContent(),'','radio control has no text label');
      assert.equal(await clockToggle.textContent(),'','spoken clock control has no text label');
      assert.equal(await radioPlay.locator('svg').count(),1,'radio icon survives state updates');
      assert.equal(await clockToggle.locator('svg').count(),1,'clock and speaker icon survives state updates');
      const saverMain=saverControls.getByRole('slider', {name:'Громкость основного звука',exact:true});
      assert.equal(await saverControls.locator('#mainValue').isVisible(),false,'standalone volume percentage is removed');
      assert.equal(await saverControls.locator('.main-fader-scale i').count(),21,'Main has static white scale ticks');
      const muteBounds=await saverControls.locator('#mainMute').boundingBox(), rangeBounds=await saverMain.boundingBox();
      assert.ok(muteBounds.height>=rangeBounds.height,'Main mute button is larger than the fader touch area');
      await saverControls.getByRole('slider', {name:'Громкость основного звука',exact:true}).fill('35');
      await page.waitForFunction(() => sentCommands.some(c => c.type === 'set_device_volume' && c.deviceId === 'main' && c.value === 35));
      assert.ok(await analog.isVisible(), 'Main fader keeps the clock open');
      await saverControls.getByRole('button', {name:'Выбрать основной вывод ПК',exact:true}).click();
      await (lite?saverControls:page).getByRole('combobox', {name:'Основной вывод ПК',exact:true}).selectOption('headphones');
      await page.waitForFunction(() => sentCommands.some(c => c.type === 'set_default_device' && c.deviceId === 'headphones'));
      if(!lite) {
        await page.getByRole('tab',{name:'Приложения',exact:true}).click();
        await page.getByRole('button',{name:'Включить заставку',exact:true}).click();
        await toolsToggle.click();
      }
      assert.ok(await analog.isVisible(), 'return from settings restores the clock');
      const sceneBounds = await saverControls.locator('#sbox').boundingBox();
      assert.ok(sceneBounds.y >= 0 && sceneBounds.y <= 18 && Math.abs(sceneBounds.height - (page.viewportSize().height - 24)) <= 2, `screensaver fills height without letterboxing: ${JSON.stringify({name,sceneBounds,viewport:page.viewportSize()})}`);
      await (idleFrame || page).locator('.clock-voice-controls [data-clock-voice="toggle"][aria-pressed="true"]').waitFor();
      assert.ok(await analog.isVisible(), 'voice activation keeps the clock open and preserves the gesture across its iframe');
      if (lite) await clockToggle.tap(); else await clockToggle.click();
      if (!lite) {
        assert.ok(await page.locator('.app').evaluate(el => el.inert), `${name}: underlying panel is protected`);
        const child = page.frames().find(frame => frame.url().includes('embeddedSaver=1'));
        assert.equal(await child.evaluate(() => sentCommands.length), 0, 'embedded clock uses the existing connection');
      }
      await page.screenshot({path:path.join(out, `idle-${name}.png`)});
      const commandsBeforeWake = await page.evaluate(() => sentCommands.filter(c => /^(set_|run_)/.test(c.type)).length);
      if (name === 'desktop') {
        await page.locator('iframe.idle-clock').focus();
        await page.keyboard.press('Escape');
      } else if (name === 'tablet') {
        await page.mouse.move(300, 300);
      } else {
        await page.touchscreen.tap(200, 200);
      }
      if (!lite) {
        assert.equal(await page.locator('iframe.idle-clock').count(), 1, 'clock stays locked after mouse, key or touch');
        await page.evaluate(() => dispatchEvent(new MessageEvent('message', {origin:location.origin, data:{type:'deckpanel:saver-dismiss'}})));
        assert.equal(await page.locator('iframe.idle-clock').count(), 1, 'dismiss messages cannot release lock');
        assert.equal(await page.locator('.clock-toolbar').count(), 0, 'clock has no top strip');
        await idleFrame.locator('[data-tile="analog"]').getByRole('button', {name:'Выключить заставку', exact:true}).click();
      }
      await page.locator(lite ? '#saver' : 'iframe.idle-clock').waitFor({state:'hidden'});
      assert.equal(await page.evaluate(() => sentCommands.filter(c => /^(set_|run_)/.test(c.type)).length), commandsBeforeWake, `${name}: wake triggered an underlying control`);
      if (!lite) assert.equal(await page.getByRole('tab', {name:'Приложения', exact:true}).getAttribute('aria-selected'), 'true', 'clock dismissal restores the current view');
      assert.deepEqual(errors, [], `${name}: idle clock errors`);
      await page.close();
    }
    console.log('PASS: all layouts, faders, 30 fps meter; volume echo protection, mute icons; configurable automatic clocks, migrated settings, lost-timer recovery and full-panel lock');
  } finally { await browser.close(); server.close(); }
})().catch(e => { console.error(e); server.close(); process.exitCode = 1; });
