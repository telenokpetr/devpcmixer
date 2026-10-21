(function () {
  'use strict';
  var timer, stopped = false, rendered = '';
  function get(url) { return fetch(url, {cache:'no-store'}).then(function (r) { if (!r.ok) throw new Error('HTTP '+r.status); return r.json(); }); }
  function element(tag, text) { var el=document.createElement(tag); if(text)el.textContent=text; return el; }
  function refresh() {
    if(stopped)return;
    get('/api/clips').then(function(clips){
      document.getElementById('connection').textContent='Приёмник работает · ждёт запись с iPad';
      var key=JSON.stringify(clips); if(key===rendered)return; rendered=key;
      document.getElementById('empty').hidden=clips.length>0;
      var box=document.getElementById('clips');
      // Retain unchanged audio elements, including one the user is listening to.
      var keep={}; clips.slice().reverse().forEach(function(clip){
        keep[clip.id]=true; if(document.getElementById('clip-'+clip.id))return;
        var row=element('article'); row.className='clip';row.id='clip-'+clip.id;
        row.appendChild(element('strong',new Date(clip.receivedAt).toLocaleString('ru-RU')+' · '+clip.seconds+' с'));
        var audio=element('audio');audio.controls=true;audio.preload='none';audio.src='/api/clips/'+clip.id+'.wav';row.appendChild(audio);
        var link=element('a','Скачать WAV');link.href=audio.src;link.download='frodo-'+clip.id+'.wav';row.appendChild(link);
        box.insertBefore(row,box.firstChild);
      });
      Array.prototype.slice.call(box.children).forEach(function(row){if(!keep[row.id.slice(5)])box.removeChild(row);});
    }).catch(function(){document.getElementById('connection').textContent='Нет связи с приёмником.';}).then(function(){if(!stopped)timer=setTimeout(refresh,2000);});
  }
  get('/api/setup').then(function(setup){document.getElementById('pin').textContent=setup.pin;document.getElementById('port').textContent=setup.port;document.getElementById('folder').textContent='Папка записей: '+setup.clipsFolder;refresh();}).catch(function(){document.getElementById('connection').textContent='Открой страницу на самом ПК через http://localhost:4781/.';});
  document.getElementById('stop').onclick=function(){stopped=true;clearTimeout(timer);fetch('/api/stop',{method:'POST'}).then(function(){document.getElementById('connection').textContent='Приёмник остановлен.';document.getElementById('pin').textContent='—';}).catch(function(){document.getElementById('connection').textContent='Соединение закрыто.';});};
})();
