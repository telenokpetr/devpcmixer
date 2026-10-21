// Real MP3 decoding / playback and gesture activation, against an isolated temporary server.
const { chromium } = require(process.env.DECKPANEL_PLAYWRIGHT || 'playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const http = require('node:http');
const web = path.resolve(__dirname, '../../agent/DeckPanel.Agent/wwwroot');
const pageHtml = `<!doctype html><script src="/speaking-clock.js"></script><button id="enable">Enable</button><button id="preview">Preview</button><script>
window.voiceStates=[]; window.started=[]; const original=AudioBufferSourceNode.prototype.start;
AudioBufferSourceNode.prototype.start=function(){if(this.buffer&&this.buffer.length>1)started.push({duration:this.buffer.duration});return original.apply(this,arguments);};
window.clock=DeckPanelSpeakingClock.create({onChange:s=>voiceStates.push(s)});
document.getElementById('enable').onclick=()=>clock.toggle();document.getElementById('preview').onclick=()=>clock.preview();
</script>`;
const server = http.createServer((req, res) => {
  const pathname = new URL(req.url, 'http://localhost').pathname;
  if (pathname === '/') { res.setHeader('Content-Type', 'text/html'); res.end(pageHtml); return; }
  const file = path.resolve(web, '.' + pathname);
  if (!file.startsWith(web + path.sep) || !fs.existsSync(file)) { res.writeHead(404); res.end(); return; }
  res.setHeader('Content-Type', file.endsWith('.mp3') ? 'audio/mpeg' : 'application/javascript');
  res.end(fs.readFileSync(file));
});
(async () => {
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const browser = await chromium.launch({executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true});
  try {
    const page = await browser.newPage();
    await page.goto(`http://127.0.0.1:${server.address().port}/`);
    await page.locator('#enable').click();
    await page.waitForFunction(() => clock.state().ready);
    await page.locator('#preview').click();
    await page.waitForFunction(() => started.length === 1 && clock.state().speaking);
    await page.waitForFunction(() => !clock.state().speaking);
    await page.locator('#preview').click();
    await page.waitForFunction(() => started.length === 2 && clock.state().speaking);
    await page.waitForFunction(() => !clock.state().speaking);
    const decoded = await page.evaluate(async () => {
      const context = new AudioContext();
      const clips = ['en/h8','es/h8','en/h20','es/h20','en/n0','es/n0','en/n100','es/n100','es/n21','en/minus','es/minus','en/temperature','es/temperature','en/forecast','es/forecast'];
      const results=[];
      for (const clip of clips) {
        const response=await fetch('/speech/'+clip+'.mp3'); if(!response.ok)throw new Error(clip);
        const buffer=await context.decodeAudioData(await response.arrayBuffer());
        const samples=buffer.getChannelData(0); let peak=0,energy=0;
        for(const sample of samples){peak=Math.max(peak,Math.abs(sample));energy+=sample*sample;}
        results.push({clip,duration:buffer.duration,peak,rms:Math.sqrt(energy/samples.length)});
      }
      await context.close(); return results;
    });
    for (const clip of decoded) { assert.ok(clip.duration > .15 && clip.duration < 12, clip.clip+' duration'); assert.ok(clip.peak > .05 && clip.rms > .005, clip.clip+' is audible'); }
    assert.equal(await page.evaluate(() => clock.state().error), '');
    await page.evaluate(() => clock.destroy());
    console.log('PASS: both real MP3 previews play; hourly, Spanish number and weather clips decode with nonzero audio; user gesture unlock works');
  } finally { await browser.close(); server.close(); }
})().catch(error => { console.error(error); server.close(); process.exitCode=1; });
