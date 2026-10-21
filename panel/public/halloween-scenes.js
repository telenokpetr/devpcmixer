/* Хэллоуин: каждый час на циферблате своя «афиша» (оригинальные рисунки в духе ужастиков).
   Координаты SVG: центр (0, 0), циферблат радиусом 270. Подключается и панелью, и lite (ES5). */
(function () {
  var EYE = '#ffb347', INK = '#07100f', MOON = '#ffd24a';
  function moon(x, y, r) { return '<circle cx="' + x + '" cy="' + y + '" r="' + (r * 1.3) + '" fill="' + MOON + '" opacity=".16"/><circle cx="' + x + '" cy="' + y + '" r="' + r + '" fill="' + MOON + '" opacity=".9"/>'; }
  function ground() { return '<path d="M-262 190 C-150 150 -60 170 0 160 C70 150 150 175 262 190 V270 H-262Z" fill="' + INK + '"/>'; }
  function pumpkin(x, y, r) {
    return '<ellipse cx="' + x + '" cy="' + y + '" rx="' + r + '" ry="' + (r * .85) + '" fill="#ff7a1a"/>' +
      '<path d="M' + (x - r * .3) + ' ' + (y - r * .1) + 'l' + (r * .22) + ' ' + (-r * .3) + 'l' + (r * .22) + ' ' + (r * .3) + 'ZM' + (x + r * .3) + ' ' + (y - r * .1) + 'l' + (-r * .22) + ' ' + (-r * .3) + 'l' + (-r * .22) + ' ' + (r * .3) + 'ZM' + (x - r * .5) + ' ' + (y + r * .25) + 'q' + (r * .5) + ' ' + (r * .5) + ' ' + r + ' 0q' + (-r * .5) + ' ' + (-r * .15) + ' ' + (-r) + ' 0Z" fill="#1b0c02"/>' +
      '<rect x="' + (x - r * .07) + '" y="' + (y - r * 1.05) + '" width="' + (r * .14) + '" height="' + (r * .25) + '" fill="#3d5a1a"/>';
  }
  function bat(x, y, s) { return '<path transform="translate(' + x + ' ' + y + ') scale(' + s + ')" d="M-18 0 Q-9 -14 0 -2 Q9 -14 18 0 Q9 -4 0 6 Q-9 -4 -18 0Z" fill="#0b1416"/>'; }
  function tomb(x, y) { return '<path d="M' + (x - 16) + ' ' + y + 'V' + (y - 34) + 'a16 16 0 0 1 32 0V' + y + 'Z" fill="#0b1416"/>'; }

  var SCENES = [
    { t: 'ДОМ НА ХОЛМЕ', s: moon(70, -70, 58) +
      '<path d="M-190 120 V40 L-175 20 V-30 L-160 -60 L-145 -30 V20 L-130 40 V120Z" fill="#0b1416"/><path d="M-175 40h8v10h-8ZM-150 40h8v10h-8Z" fill="' + EYE + '"/>' + ground() + pumpkin(-120, 172, 14) + pumpkin(120, 172, 12) + bat(-60, -150, 1) + bat(150, -150, .9) },
    { t: 'ПРИЗРАК ПОЛНОЧИ', s: moon(-110, -110, 40) +
      '<path d="M-60 120 V-30 a60 70 0 0 1 120 0 V120 l-20 -18 l-20 18 l-20 -18 l-20 18 l-20 -18Z" fill="#e8f0ee" opacity=".92"/><ellipse cx="-22" cy="-30" rx="9" ry="14" fill="' + INK + '"/><ellipse cx="22" cy="-30" rx="9" ry="14" fill="' + INK + '"/><ellipse cx="0" cy="10" rx="9" ry="14" fill="' + INK + '"/>' + ground() + tomb(-170, 175) + tomb(170, 178) + bat(130, -120, .9) },
    { t: 'ЧЕРЕП', s: '<circle cx="0" cy="-35" r="75" fill="#e8e3d0"/><rect x="-42" y="20" width="84" height="55" rx="10" fill="#e8e3d0"/><ellipse cx="-28" cy="-30" rx="20" ry="24" fill="' + INK + '"/><ellipse cx="28" cy="-30" rx="20" ry="24" fill="' + INK + '"/><circle cx="-28" cy="-28" r="6" fill="' + EYE + '"/><circle cx="28" cy="-28" r="6" fill="' + EYE + '"/><path d="M0 -4 l-9 20 h18Z" fill="' + INK + '"/><path d="M-30 35v34M-10 35v34M10 35v34M30 35v34" stroke="' + INK + '" stroke-width="4"/>' },
    { t: 'НОЧЬ ТЫКВ', s: moon(-130, -120, 36) + ground() + pumpkin(0, 120, 90) + pumpkin(-150, 175, 36) + pumpkin(150, 178, 30) },
    { t: 'СТАЯ', s: moon(0, -60, 90) + bat(-120, -100, 1.6) + bat(110, -120, 1.4) + bat(-40, 20, 1.1) + bat(70, 10, 1.7) + bat(-170, 40, .9) + bat(160, 50, 1) + bat(0, -160, 1.2) },
    { t: 'ПАУТИНА', s: '<g stroke="#cfd8d6" stroke-width="2" fill="none" opacity=".75"><path d="M-260 -190 L0 0 M-120 -240 L0 0 M0 -270 L0 0 M120 -240 L0 0 M260 -190 L0 0"/><path d="M-130 -95 Q-60 -80 -60 -125 M-200 -140 Q-90 -110 -100 -190 M-70 -50 Q-20 -45 -25 -85 M130 -95 Q60 -80 60 -125 M200 -140 Q90 -110 100 -190 M70 -50 Q20 -45 25 -85"/></g><path d="M0 -50 V70" stroke="#cfd8d6" stroke-width="2" opacity=".8"/><ellipse cx="0" cy="95" rx="26" ry="32" fill="#0b1416"/><circle cx="0" cy="62" r="15" fill="#0b1416"/><circle cx="-5" cy="60" r="3" fill="#ff3b3b"/><circle cx="5" cy="60" r="3" fill="#ff3b3b"/><path d="M-22 80 l-45 -20 l-20 35 M-24 95 l-55 5 l-15 30 M22 80 l45 -20 l20 35 M24 95 l55 5 l15 30" stroke="#0b1416" stroke-width="5" fill="none"/>' },
    { t: 'ЧЁРНЫЙ КОТ', s: moon(0, -30, 105) + ground() +
      '<path d="M-60 175 C-65 90 -40 30 -5 20 C-10 -5 -5 -25 0 -35 L-14 -62 L8 -50 L28 -50 L50 -62 L40 -35 C46 -12 40 8 28 22 C60 40 75 110 70 175Z" fill="#05090a"/><path d="M60 175 C100 150 125 120 110 80 C105 65 90 70 98 85 C108 110 90 140 55 160Z" fill="#05090a"/><ellipse cx="2" cy="-22" rx="5" ry="9" fill="' + EYE + '"/><ellipse cx="30" cy="-22" rx="5" ry="9" fill="' + EYE + '"/>' },
    { t: 'КОТЁЛ ВЕДЬМЫ', s: '<path d="M-110 120 C-120 60 -90 30 -70 30 H70 C90 30 120 60 110 120 C100 165 -100 165 -110 120Z" fill="#05090a"/><ellipse cx="0" cy="30" rx="72" ry="14" fill="#3fbf5f"/><circle cx="-30" cy="0" r="14" fill="#7be08f" opacity=".85"/><circle cx="20" cy="-30" r="20" fill="#7be08f" opacity=".7"/><circle cx="45" cy="-5" r="9" fill="#7be08f" opacity=".85"/><circle cx="-10" cy="-60" r="9" fill="#7be08f" opacity=".6"/>' +
      '<path d="M-60 175 q20 -40 0 -55 q40 10 30 55Z M0 180 q20 -50 -5 -65 q50 15 35 65Z M55 175 q15 -35 0 -48 q35 8 25 48Z" fill="#ff7a1a"/>' + ground() },
    // старые фильмы (общественное достояние): оригинальные рисунки по мотивам
    { t: 'НОСФЕРАТУ · 1922', s: moon(-150, -130, 34) +
      '<path d="M-200 200 V-40 a200 220 0 0 1 400 0 V200Z" fill="#05090a"/><path d="M-60 175 L-85 40 Q-90 -10 -40 -40 L-40 -70 L40 -70 L40 -40 Q90 -10 85 40 L60 175Z" fill="#0b0f10"/>' +
      '<ellipse cx="0" cy="-35" rx="34" ry="52" fill="#d8d8c0"/><path d="M-34 -45 L-62 -90 L-30 -75Z M34 -45 L62 -90 L30 -75Z" fill="#d8d8c0"/>' +
      '<ellipse cx="-13" cy="-48" rx="7" ry="9" fill="#07100f"/><ellipse cx="13" cy="-48" rx="7" ry="9" fill="#07100f"/><path d="M-5 -30 L0 -12 L5 -30Z" fill="#c9c9b0"/><path d="M-8 -6 l3 12 l3 -12ZM5 -6 l3 12 l3 -12Z" fill="#fff"/>' +
      '<path d="M-120 130 l-30 -20 M-120 130 l-34 -4 M-120 130 l-28 14 M120 130 l30 -20 M120 130 l34 -4 M120 130 l28 14" stroke="#d8d8c0" stroke-width="5" stroke-linecap="round"/>' + ground() },
    { t: 'КАБИНЕТ ДОКТОРА КАЛИГАРИ · 1920', s: moon(130, -140, 30) +
      '<path d="M-250 190 L-210 -80 L-130 -30 L-120 190Z" fill="#05090a"/><path d="M-90 190 L-60 -130 L20 -60 L40 190Z" fill="#0b1416"/><path d="M70 190 L110 -40 L200 -90 L230 190Z" fill="#05090a"/>' +
      '<path d="M-190 20 l22 8 l-4 28 l-22 -6Z M-45 -60 l24 10 l-4 30 l-24 -8Z M135 20 l24 -10 l4 28 l-24 8Z" fill="' + EYE + '"/>' +
      '<path d="M-6 190 V-10 M-6 -10 L-24 -62 L18 -52 Z" stroke="#e8e3d0" stroke-width="3" fill="#e8e3d0" opacity=".0"/><path d="M-12 190 L-8 80 L-14 10 L12 10 L8 80 L16 190Z" fill="#e8e3d0"/><circle cx="0" cy="-5" r="14" fill="#e8e3d0"/><path d="M-22 -14 H22 L10 -52 H-10Z" fill="#05090a"/><path d="M12 30 L70 20 M-12 30 L-70 20" stroke="#e8e3d0" stroke-width="6" stroke-linecap="round"/>' },
    { t: 'ПРИЗРАК ОПЕРЫ · 1925', s: '<path d="M-130 200 V40 C-130 -40 -70 -100 0 -100 C70 -100 130 -40 130 40 V200Z" fill="#05090a"/>' +
      '<ellipse cx="0" cy="-10" rx="62" ry="78" fill="#efeadb"/><path d="M-62 -30 C-62 -70 -20 -88 0 -88 C20 -88 62 -70 62 -30Z" fill="#05090a"/><path d="M-70 -40 H70 L52 -110 H-52Z" fill="#05090a"/><path d="M-70 -40 H70" stroke="#c43b3b" stroke-width="6"/>' +
      '<ellipse cx="22" cy="-8" rx="13" ry="15" fill="#07100f"/><ellipse cx="-24" cy="-8" rx="10" ry="10" fill="#07100f"/><path d="M-30 50 Q0 70 30 50" stroke="#05090a" stroke-width="4" fill="none"/>' +
      '<path d="M-150 100 L-60 80 L-60 130 L-150 170Z" fill="#1b0c0c"/><circle cx="110" cy="130" r="14" fill="#c43b3b"/><path d="M110 144 V190" stroke="#3d5a1a" stroke-width="5"/>' },
    { t: 'НОЧЬ ЖИВЫХ МЕРТВЕЦОВ · 1968', s: moon(-120, -120, 44) +
      '<path d="M-250 120 V50 L-190 10 L-130 50 V120Z" fill="#05090a"/><path d="M-200 60h14v18h-14Z" fill="' + EYE + '"/><path d="M180 20 V130 M180 70 l-45 -35 M180 90 l40 -30 M180 50 l20 -35" stroke="#05090a" stroke-width="8" fill="none"/>' + ground() +
      '<path d="M-30 190 L-24 60 L-20 20 L20 20 L26 60 L34 190Z" fill="#05090a"/><circle cx="0" cy="2" r="18" fill="#05090a"/><path d="M-20 30 L-85 5 L-100 -15 M20 30 L85 5 L100 -15" stroke="#05090a" stroke-width="11" stroke-linecap="round" fill="none"/>' }
  ];
  // афиши фильмов чередуются с хэллоуинскими
  var ORDER = [0, 8, 1, 9, 2, 3, 10, 4, 5, 11, 6, 7], ALL = SCENES;
  SCENES = [];
  for (var oi = 0; oi < ORDER.length; oi++) SCENES.push(ALL[ORDER[oi]]);

  window.DeckPanelHalloween = {
    count: SCENES.length,
    index: function (hour) { return ((hour % SCENES.length) + SCENES.length) % SCENES.length; },
    title: function (hour) { return SCENES[this.index(hour)].t; },
    svg: function (hour) { return SCENES[this.index(hour)].s; }
  };
})();
