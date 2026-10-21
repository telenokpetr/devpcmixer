// Isolated launch checks; no connection to the installed agent or real audio playback.
const {chromium}=require(process.env.DECKPANEL_PLAYWRIGHT || 'playwright');
const http=require('node:http'),fs=require('node:fs'),path=require('node:path'),assert=require('node:assert/strict');
const web=path.resolve(__dirname,'../../agent/DeckPanel.Agent/wwwroot');
const server=http.createServer((req,res)=>{
  const pathname=new URL(req.url,'http://localhost').pathname;
  const file=path.join(web,pathname==='/'?'index.html':pathname);
  if(!file.startsWith(web+path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()){res.writeHead(404);res.end();return;}
  res.setHeader('Content-Type',({'.html':'text/html','.js':'application/javascript','.css':'text/css','.png':'image/png'})[path.extname(file)] || 'application/octet-stream');
  res.end(fs.readFileSync(file));
});
(async()=>{
  await new Promise(resolve=>server.listen(0,'127.0.0.1',resolve));
  const browser=await chromium.launch({executablePath:'C:/Program Files/Google/Chrome/Application/chrome.exe',headless:true});
  try {
    for(const mode of ['normal','missing-settings','canvas-error','legacy-entry']){
      const page=await browser.newPage({viewport:{width:1024,height:768},userAgent:'Mozilla/5.0 (iPad; CPU OS 9_3_5 like Mac OS X) AppleWebKit/601.1.46 Mobile/13G36'});
      await page.addInitScript(()=>{
        Object.defineProperty(navigator,'standalone',{value:true});
        window.WebSocket=class {
          constructor(){this.readyState=1;setTimeout(()=>this.onopen?.(),0);}
          send(text){if(JSON.parse(text).type==='hello')setTimeout(()=>this.onmessage?.({data:JSON.stringify({type:'welcome',paired:false})}),0);}
          close(){this.readyState=3;}
        };
      });
      if(mode==='missing-settings')await page.route('**/saver-settings.js*',route=>route.abort());
      if(mode==='canvas-error')await page.route('**/vintage-meter.js*',route=>route.fulfill({contentType:'application/javascript',body:"window.DeckPanelMeter={create:function(){throw new Error('fixture canvas failure');}};"}));
      await page.goto(`http://127.0.0.1:${server.address().port}/${mode==='legacy-entry'?'':'lite.html?ui=19'}`);
      if(mode==='canvas-error'){
        await page.getByText(/fixture canvas failure/).waitFor();
        assert.ok(await page.locator('#liteBoot').isVisible(),'startup errors show a recovery message');
      }else{
        await page.locator('#pair:not(.hide)').waitFor();
        assert.equal(await page.locator('#liteBuild').textContent(),'Lite 19');
        assert.equal(await page.locator('#liteBoot').isVisible(),false,'successful startup removes its overlay');
        if(mode==='legacy-entry')assert.ok(page.url().includes('/lite.html'),'old iOS root entries route to Lite');
        if(mode==='missing-settings'){
          await page.getByRole('button',{name:'Настройки панели'}).click();
          await page.locator('#liteSaverDelay').selectOption('180');
          assert.equal(await page.evaluate(()=>JSON.parse(localStorage.getItem('dp.saver.settings')).delaySeconds),180);
        }
      }
      await page.close();
    }
    console.log('PASS: legacy entry routing, Home Screen startup, missing optional settings script and visible canvas-error recovery');
  }finally{await browser.close();server.close();}
})().catch(error=>{console.error(error);server.close();process.exitCode=1;});
