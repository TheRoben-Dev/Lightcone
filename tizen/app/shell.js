/*
 * Lightcone TV shell for Samsung (Tizen) TVs.
 *
 * Everything you see in Lightcone comes from the Lightcone Server: this page only finds the server,
 * checks that it answers, and then hands the whole screen to the server's web app (a top-level
 * navigation, so the pairing cookie stays first-party). The web app runs in TV mode (?tv=tizen):
 * D-pad focus, remote keys, a 10-foot layout. Because the UI lives on the server, Lightcone updates
 * whenever the server does; this shell only checks GitHub for new versions of itself (tags tizen-v*).
 *
 * Coming back: when Back is pressed on Lightcone's home screen the web app steps back in history,
 * which lands here again, and we offer Exit / Keep watching / Change server.
 *
 * Written as plain ES5 so it runs on 2017+ TVs (Tizen 3, Chromium 47).
 */
(function () {
  'use strict';

  var INFO = window.LC_SHELL || {};
  var VERSION = INFO.version || '0.0.0-dev';
  var REPO = INFO.repo || 'TheRoben-Dev/Lightcone';
  var DEFAULT_SERVER = INFO.server || '';
  var DEFAULT_PORT = 8650;

  var KEY = {
    LEFT: 37, UP: 38, RIGHT: 39, DOWN: 40, ENTER: 13,
    BACK: 10009, ESC: 27, BACKSPACE: 8,
    RED: 403, GREEN: 404, YELLOW: 405, BLUE: 406,
    EXIT: 10182
  };

  // Media and colour keys only reach a page once registered. Registration is per app, so it also
  // covers the server's web app after we hand over.
  var REMOTE_KEYS = ['MediaPlayPause', 'MediaPlay', 'MediaPause', 'MediaStop', 'MediaFastForward', 'MediaRewind',
    'MediaTrackPrevious', 'MediaTrackNext', 'ColorF0Red', 'ColorF1Green', 'ColorF2Yellow', 'ColorF3Blue',
    '0', '1', '2', '3', '4', '5', '6', '7', '8', '9', 'Info', 'Caption'];

  var store = safeStorage('localStorage');
  var session = safeStorage('sessionStorage');

  var $ = function (id) { return document.getElementById(id); };
  var current = null;          // the screen on show
  var focusEl = null;
  var typed = '';
  var splashTimer = 0;
  var probeToken = 0;

  // ================================================================ boot

  function boot() {
    registerKeys();
    $('version').textContent = 'TV app ' + VERSION;
    buildKeyboard();
    wire();
    document.addEventListener('keydown', onKey, true);
    window.addEventListener('pageshow', function (e) { if (e.persisted) arrive(); });
    startDust();
    arrive();
  }

  /** Called on launch and whenever history brings us back from the web app. */
  function arrive() {
    document.body.classList.remove('away');
    var back = session.get('lc.away') === '1';
    session.remove('lc.away');
    var stage = document.body;
    stage.classList.add('lit');
    if (back || session.get('lc.lit') === '1') stage.classList.add('quick');
    session.set('lc.lit', '1');

    var server = savedServer();
    if (back && server) return show('leave');
    if (!server) return setTimeout(function () { openSetup(false); }, 1700);
    launch(server);
  }

  // ================================================================ server address

  function savedServer() {
    return store.get('lc.server') || (DEFAULT_SERVER ? normalize(DEFAULT_SERVER) : '');
  }

  /**
   * Turns what someone typed into a base URL. A bare IP or local name is the LAN: http on 8650.
   * A domain (a Tailscale Funnel name, your own domain) is the internet: https on 443.
   */
  function normalize(raw) {
    var s = String(raw || '').replace(/\s+/g, '').replace(/\/+$/, '');
    if (!s) return '';
    var scheme = '';
    var m = /^(https?):\/\//i.exec(s);
    if (m) { scheme = m[1].toLowerCase(); s = s.slice(m[0].length); }
    var slash = s.indexOf('/');
    var hostPort = slash >= 0 ? s.slice(0, slash) : s;
    var path = slash >= 0 ? s.slice(slash) : '';
    var host = hostPort, port = '';
    var colon = hostPort.lastIndexOf(':');
    if (colon > 0 && /^\d+$/.test(hostPort.slice(colon + 1))) { host = hostPort.slice(0, colon); port = hostPort.slice(colon + 1); }
    if (!/^[a-z0-9.\-]+$/i.test(host) || host.charAt(0) === '.' || host.charAt(host.length - 1) === '.') return '';
    var local = /^\d{1,3}(\.\d{1,3}){3}$/.test(host) || host.indexOf('.') < 0 || /\.(local|lan|home|internal)$/i.test(host);
    if (!scheme) scheme = local ? 'http' : 'https';
    if (!port && local && scheme === 'http') port = String(DEFAULT_PORT);
    return scheme + '://' + host.toLowerCase() + (port ? ':' + port : '') + path;
  }

  function prettyServer(url) {
    return String(url).replace(/^https?:\/\//, '');
  }

  // ================================================================ launching

  function launch(server) {
    show('splash');
    var status = $('splash-status');
    status.textContent = 'Connecting to ' + prettyServer(server);
    status.className = 'status pulse';
    $('splash-hint').className = 'hint on';
    var token = ++probeToken;
    var started = Date.now();
    var minSplash = document.body.classList.contains('quick') ? 400 : 2600;

    var checks = [probe(server), checkForUpdate()];
    Promise.all(checks.map(settle)).then(function (r) {
      if (token !== probeToken || current !== 'splash') return;
      var wait = Math.max(0, minSplash - (Date.now() - started));
      splashTimer = setTimeout(function () {
        if (token !== probeToken || current !== 'splash') return;
        if (!r[0].ok) return showError(server, r[0].error);
        var update = r[1].ok ? r[1].value : null;
        if (update) return showUpdate(update, function () { go(server); });
        go(server);
      }, wait);
    });
  }

  /** Hands the screen to the server's web app. */
  function go(server) {
    document.body.classList.add('away');
    session.set('lc.away', '1');
    stopDust();
    setTimeout(function () {
      var sep = server.indexOf('?') >= 0 ? '&' : '?';
      location.href = server + '/' + sep + 'tv=tizen&shell=' + encodeURIComponent(VERSION);
    }, 450);
  }

  /** Resolves when the server answers at all (no-cors: we only need to know it's there). */
  function probe(server) {
    return timeout(fetch(server + '/api/hello', { mode: 'no-cors', cache: 'no-store', credentials: 'omit' }), 9000)
      .then(function () { return true; }, function (e) {
        throw new Error(e && e.message === 'timeout' ? 'timeout' : 'network');
      });
  }

  function showError(server, err) {
    var https = server.indexOf('https:') === 0;
    $('error-title').textContent = prettyServer(server);
    $('error-text').textContent = err && err.message === 'timeout'
      ? 'The server took too long to answer. Check that it is switched on and that this TV is online, then try again.'
      : https
        ? 'Nothing answered at that address. Check the spelling, and that the server’s internet access (Tailscale Funnel or reverse proxy) is running.'
        : 'Nothing answered at that address. Check the spelling, that the server is on, and that this TV is on the same network.';
    show('error');
  }

  // ================================================================ updates (this shell only)

  /**
   * The newest TV app on GitHub, if newer than this one: releases tagged tizen-v<version>. Test
   * builds (tizen-v0.2.0-test.3) see test releases too. Checked at most every 12 hours.
   */
  function checkForUpdate() {
    var last = Number(store.get('lc.updateCheck') || 0);
    var cached = store.get('lc.updateFound');
    if (Date.now() - last < 12 * 3600 * 1000) {
      return Promise.resolve(cached ? pickIfNewer(parseJson(cached)) : null);
    }
    var url = 'https://api.github.com/repos/' + REPO + '/releases?per_page=40';
    return timeout(fetch(url, { cache: 'no-store', credentials: 'omit', headers: { Accept: 'application/vnd.github+json' } }), 6000)
      .then(function (r) { if (!r.ok) throw new Error('http ' + r.status); return r.json(); })
      .then(function (list) {
        store.set('lc.updateCheck', String(Date.now()));
        var best = newestRelease(list);
        store.set('lc.updateFound', best ? JSON.stringify(best) : '');
        return pickIfNewer(best);
      });
  }

  function newestRelease(list) {
    var allowTest = isTest(VERSION);
    var best = null;
    for (var i = 0; i < (list || []).length; i++) {
      var r = list[i];
      if (!r || r.draft || typeof r.tag_name !== 'string' || r.tag_name.indexOf('tizen-v') !== 0) continue;
      var v = r.tag_name.slice('tizen-v'.length);
      if (!parseVersion(v) || (isTest(v) && !allowTest)) continue;
      if (!best || compareVersions(v, best.version) > 0) {
        best = { version: v, notes: String(r.body || '').slice(0, 600), url: r.html_url };
      }
    }
    return best;
  }

  function pickIfNewer(rel) {
    if (!rel || compareVersions(rel.version, VERSION) <= 0) return null;
    if (store.get('lc.updateSkip') === rel.version) return null;
    return rel;
  }

  function showUpdate(rel, next) {
    $('update-version').textContent = rel.version;
    $('update-notes').textContent = cleanNotes(rel.notes);
    updateNext = next;
    updateRelease = rel;
    show('update');
  }
  var updateNext = null, updateRelease = null;

  function cleanNotes(md) {
    return String(md || '').replace(/[#*_`>]/g, '').replace(/\n{3,}/g, '\n\n').trim();
  }

  function isTest(v) { return /-test\.\d+$/.test(v); }

  function parseVersion(v) {
    var m = /^(\d+)\.(\d+)\.(\d+)(?:-test\.(\d+))?$/.exec(v);
    return m ? [Number(m[1]), Number(m[2]), Number(m[3]), m[4] == null ? Infinity : Number(m[4])] : null;
  }

  /** 0.2.0 > 0.2.0-test.9 > 0.2.0-test.3 > 0.1.4 */
  function compareVersions(a, b) {
    var x = parseVersion(a), y = parseVersion(b);
    if (!x || !y) return x ? 1 : y ? -1 : 0;
    for (var i = 0; i < 4; i++) if (x[i] !== y[i]) return x[i] > y[i] ? 1 : -1;
    return 0;
  }

  // ================================================================ setup (address entry)

  var LAYOUT = [
    ['1', '2', '3', '4', '5', '6', '7', '8', '9', '0'],
    ['q', 'w', 'e', 'r', 't', 'y', 'u', 'i', 'o', 'p'],
    ['a', 's', 'd', 'f', 'g', 'h', 'j', 'k', 'l', '-'],
    ['z', 'x', 'c', 'v', 'b', 'n', 'm', '.', ':', '/'],
    [{ label: 'https://', text: 'https://', cls: 'wide' }, { label: '.ts.net', text: '.ts.net', cls: 'wide' },
      { label: ':8650', text: ':8650', cls: 'wide' }, { label: 'Delete', act: 'del', cls: 'wide' }, { label: 'Clear', act: 'clear', cls: 'wide' }]
  ];

  function buildKeyboard() {
    var kb = $('kb');
    for (var r = 0; r < LAYOUT.length; r++) {
      var row = document.createElement('div');
      row.className = 'row';
      for (var c = 0; c < LAYOUT[r].length; c++) {
        var k = LAYOUT[r][c];
        if (typeof k === 'string') k = { label: k, text: k };
        var b = document.createElement('button');
        b.className = 'k focusable' + (k.cls ? ' ' + k.cls : '');
        b.textContent = k.label;
        if (k.text) b.setAttribute('data-text', k.text);
        if (k.act) b.setAttribute('data-act', k.act);
        row.appendChild(b);
      }
      kb.appendChild(row);
    }
  }

  function openSetup(cancellable) {
    var s = store.get('lc.server') || DEFAULT_SERVER || '';
    typed = prettyServer(s).replace(/:8650$/, '');
    $('setup-cancel').style.display = cancellable ? '' : 'none';
    renderField();
    show('setup', document.querySelector('#kb .k'));
  }

  function renderField(note) {
    var t = $('field-text');
    t.textContent = typed || 'server address';
    t.className = typed ? '' : 'field-text-empty';
    var url = normalize(typed);
    $('field-note').textContent = note || (url ? 'Will connect to ' + url : ' ');
    $('field').className = 'field';
  }

  function typeText(s) {
    if (typed.length + s.length > 120) return;
    typed += s;
    renderField();
  }

  function submitSetup() {
    var url = normalize(typed);
    if (!url) {
      renderField('That doesn’t look like an address yet.');
      var f = $('field');
      f.className = 'field';
      void f.offsetWidth;
      f.className = 'field bad';
      return;
    }
    store.set('lc.server', url);
    launch(url);
  }

  // ================================================================ screens + focus

  function show(name, focusTarget) {
    clearTimeout(splashTimer);
    current = name;
    var screens = document.querySelectorAll('.screen');
    for (var i = 0; i < screens.length; i++) {
      screens[i].className = 'screen' + (screens[i].id === name ? ' on' : '');
    }
    if (name === 'leave') $('leave-server').textContent = 'Server: ' + prettyServer(savedServer());
    var first = focusTarget || document.querySelector('#' + name + ' .focusable');
    setFocus(first && visible(first) ? first : null);
  }

  function setFocus(el) {
    if (focusEl) focusEl.className = focusEl.className.replace(/\s*\bfocus\b/g, '');
    focusEl = el;
    if (el) el.className += ' focus';
  }

  function visible(el) {
    return el.offsetParent !== null && el.style.display !== 'none';
  }

  function candidates() {
    if (!current) return [];
    var all = document.querySelectorAll('#' + current + ' .focusable');
    var out = [];
    for (var i = 0; i < all.length; i++) if (visible(all[i])) out.push(all[i]);
    return out;
  }

  /** Spatial navigation: the nearest focusable in the pressed direction, preferring straight lines. */
  function move(dx, dy) {
    var list = candidates();
    if (!list.length) return;
    if (!focusEl || list.indexOf(focusEl) < 0) return setFocus(list[0]);
    var a = focusEl.getBoundingClientRect();
    var ax = a.left + a.width / 2, ay = a.top + a.height / 2;
    var best = null, bestScore = Infinity;
    for (var i = 0; i < list.length; i++) {
      var el = list[i];
      if (el === focusEl) continue;
      var b = el.getBoundingClientRect();
      var bx = b.left + b.width / 2, by = b.top + b.height / 2;
      var along = dx ? (bx - ax) * dx : (by - ay) * dy;
      if (along <= 1) continue;
      // Overlap on the cross axis counts as "straight ahead".
      var cross = dx ? Math.max(0, Math.abs(by - ay) - (a.height + b.height) / 2) : Math.max(0, Math.abs(bx - ax) - (a.width + b.width) / 2);
      var score = along + cross * 4 + (dx ? Math.abs(by - ay) * 0.3 : Math.abs(bx - ax) * 0.3);
      if (score < bestScore) { bestScore = score; best = el; }
    }
    if (best) setFocus(best);
  }

  function activate(el) {
    if (!el) return;
    el.className += ' press';
    setTimeout(function () { el.className = el.className.replace(/\s*\bpress\b/g, ''); }, 120);
    var text = el.getAttribute('data-text');
    var act = el.getAttribute('data-act');
    if (text) return typeText(text);
    if (act === 'del') { typed = typed.slice(0, -1); return renderField(); }
    if (act === 'clear') { typed = ''; return renderField(); }
    var fn = ACTIONS[el.id];
    if (fn) fn();
  }

  var ACTIONS = {
    connect: submitSetup,
    'setup-cancel': function () { var s = savedServer(); if (s) launch(s); },
    retry: function () { launch(savedServer()); },
    'error-change': function () { openSetup(!!savedServer()); },
    'error-exit': exitApp,
    'leave-exit': exitApp,
    'leave-stay': function () { go(savedServer()); },
    'leave-change': function () { openSetup(true); },
    'update-later': function () { if (updateNext) updateNext(); },
    'update-skip': function () { if (updateRelease) store.set('lc.updateSkip', updateRelease.version); if (updateNext) updateNext(); }
  };

  function wire() {
    // Pointer support too (the Smart Remote's pointer, a mouse in a browser).
    document.addEventListener('mouseover', function (e) {
      var t = closestFocusable(e.target);
      if (t && candidates().indexOf(t) >= 0) setFocus(t);
    });
    document.addEventListener('click', function (e) {
      var t = closestFocusable(e.target);
      if (t && candidates().indexOf(t) >= 0) { setFocus(t); activate(t); }
    });
  }

  function closestFocusable(el) {
    while (el && el !== document.body) {
      if (el.className && /\bfocusable\b/.test(el.className)) return el;
      el = el.parentNode;
    }
    return null;
  }

  // ================================================================ keys

  function onKey(e) {
    var code = e.keyCode;
    var handled = true;
    if (code === KEY.LEFT) move(-1, 0);
    else if (code === KEY.RIGHT) move(1, 0);
    else if (code === KEY.UP) move(0, -1);
    else if (code === KEY.DOWN) move(0, 1);
    else if (code === KEY.ENTER) activate(focusEl);
    else if (code === KEY.BACK || code === KEY.ESC) back();
    else if (code === KEY.RED || (code === KEY.BACKSPACE && current === 'setup')) {
      if (current === 'setup') { typed = typed.slice(0, -1); renderField(); }
      else if (current === 'splash' || current === 'error' || current === 'leave') openSetup(!!savedServer());
    }
    else if (code === KEY.GREEN && current === 'setup') submitSetup();
    else if (current === 'setup' && e.key && e.key.length === 1 && /[a-z0-9.:\/\-_]/i.test(e.key)) typeText(e.key.toLowerCase());
    else if (current === 'setup' && code >= 48 && code <= 57) typeText(String(code - 48));
    else handled = false;
    if (handled) { e.preventDefault(); e.stopPropagation(); }
  }

  function back() {
    switch (current) {
      case 'setup':
        if (savedServer() && $('setup-cancel').style.display !== 'none') ACTIONS['setup-cancel']();
        else exitApp();
        break;
      case 'update':
        ACTIONS['update-later']();
        break;
      case 'splash':
        probeToken++;
        exitApp();
        break;
      default:
        exitApp();
    }
  }

  function exitApp() {
    try {
      window.tizen.application.getCurrentApplication().exit();
    } catch (e) {
      // Not on a TV (a browser preview): there is nothing to exit, so just say goodbye.
      document.body.classList.add('away');
    }
  }

  function registerKeys() {
    try {
      var input = window.tizen && window.tizen.tvinputdevice;
      if (!input) return;
      var supported = {};
      var list = input.getSupportedKeys();
      for (var i = 0; i < list.length; i++) supported[list[i].name] = true;
      var names = [];
      for (var j = 0; j < REMOTE_KEYS.length; j++) if (supported[REMOTE_KEYS[j]]) names.push(REMOTE_KEYS[j]);
      if (input.registerKeyBatch) input.registerKeyBatch(names);
      else for (var k = 0; k < names.length; k++) input.registerKey(names[k]);
    } catch (e) { /* older firmware: arrows, OK and Back still work */ }
  }

  // ================================================================ dust in the beam

  var dustRaf = 0;

  function startDust() {
    var canvas = $('dust');
    var ctx = canvas.getContext && canvas.getContext('2d');
    if (!ctx) return;
    var w = 0, h = 0, scale = 1;
    var motes = [];
    function size() {
      // Half resolution is plenty for soft dots and halves the fill cost on TV GPUs.
      scale = 0.5;
      w = canvas.width = Math.round(window.innerWidth * scale);
      h = canvas.height = Math.round(window.innerHeight * scale);
    }
    size();
    window.addEventListener('resize', size);
    var rem = window.innerWidth / 120 * scale;
    var lampX = 9 * rem, lampY = 7 * rem, angle = 18 * Math.PI / 180;
    for (var i = 0; i < 70; i++) motes.push(spawn(true));

    function spawn(anywhere) {
      // Somewhere inside the cone: a distance along the beam and an offset across it.
      var d = (anywhere ? Math.random() : Math.random() * 0.2) * w * 1.1;
      var spread = (d / (w * 1.4)) * 0.62;
      var off = (Math.random() - 0.5) * 2 * spread * d;
      return {
        x: lampX + Math.cos(angle) * d - Math.sin(angle) * off,
        y: lampY + Math.sin(angle) * d + Math.cos(angle) * off,
        vx: (Math.random() - 0.3) * 0.12 * rem,
        vy: (Math.random() - 0.5) * 0.06 * rem,
        r: (0.06 + Math.random() * 0.14) * rem,
        a: 0.15 + Math.random() * 0.45,
        tw: Math.random() * Math.PI * 2
      };
    }

    var last = 0;
    function frame(t) {
      dustRaf = requestAnimationFrame(frame);
      if (t - last < 32) return; // ~30 fps is enough for drifting dust
      last = t;
      ctx.clearRect(0, 0, w, h);
      for (var i = 0; i < motes.length; i++) {
        var m = motes[i];
        m.x += m.vx; m.y += m.vy; m.tw += 0.05;
        if (m.x > w || m.y > h || m.y < 0) { motes[i] = spawn(false); continue; }
        var dist = Math.sqrt((m.x - lampX) * (m.x - lampX) + (m.y - lampY) * (m.y - lampY));
        var fall = Math.max(0, 1 - dist / (w * 1.05));
        ctx.globalAlpha = m.a * fall * (0.65 + 0.35 * Math.sin(m.tw));
        ctx.fillStyle = '#ffe2b8';
        ctx.beginPath();
        ctx.arc(m.x, m.y, m.r, 0, Math.PI * 2);
        ctx.fill();
      }
    }
    dustRaf = requestAnimationFrame(frame);
  }

  function stopDust() { cancelAnimationFrame(dustRaf); }

  // ================================================================ helpers

  function timeout(p, ms) {
    return new Promise(function (resolve, reject) {
      var t = setTimeout(function () { reject(new Error('timeout')); }, ms);
      p.then(function (v) { clearTimeout(t); resolve(v); }, function (e) { clearTimeout(t); reject(e); });
    });
  }

  function settle(p) {
    return p.then(function (v) { return { ok: true, value: v }; }, function (e) { return { ok: false, error: e }; });
  }

  function parseJson(s) { try { return JSON.parse(s); } catch (e) { return null; } }

  function safeStorage(kind) {
    var s = null;
    try { s = window[kind]; s.getItem('x'); } catch (e) { s = null; }
    var mem = {};
    return {
      get: function (k) { try { return s ? s.getItem(k) : (k in mem ? mem[k] : null); } catch (e) { return null; } },
      set: function (k, v) { try { if (s) s.setItem(k, v); else mem[k] = v; } catch (e) {} },
      remove: function (k) { try { if (s) s.removeItem(k); else delete mem[k]; } catch (e) {} }
    };
  }

  // For tests in a desktop browser.
  window.__lcShell = { normalize: normalize, compareVersions: compareVersions, newestRelease: newestRelease };

  if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', boot);
  else boot();
})();
