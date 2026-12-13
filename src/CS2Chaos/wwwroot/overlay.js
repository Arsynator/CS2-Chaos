// CS2 Chaos overlay: renders the state pushed over /ws. Vanilla JS, no dependencies.
(function () {
  "use strict";

  var WINNER_MS = 3500;
  var query = new URLSearchParams(location.search);
  var pos = query.get("pos");
  var THEMES = ["chaos", "cs2"];
  var fixedTheme = THEMES.indexOf(query.get("theme")) >= 0 ? query.get("theme") : null; // ?theme= pins a look per Browser Source
  var stage = document.getElementById("stage");
  if (["tl", "tr", "bl", "br"].indexOf(pos) >= 0) stage.className = "pos-" + pos;

  var el = {
    vote: document.getElementById("vote"),
    clock: document.getElementById("clock"),
    options: document.getElementById("options"),
    between: document.getElementById("between"),
    winner: document.getElementById("winner"),
    winnerName: document.getElementById("winner-name"),
    active: document.getElementById("active"),
    foot: document.getElementById("foot"),
  };

  var lastPhase = null;
  var lastFlashed = null;
  var winnerTimer = null;
  var RARITY = ["#4b69ff", "#8847ff", "#d32ce6", "#eb4b4b"];
  var lastOptionNames = [];

  function applyTheme(id) {
    if (fixedTheme) id = fixedTheme;
    if (THEMES.indexOf(id) < 0) id = "chaos";
    var root = document.documentElement;
    if (id === "chaos") { if (root.dataset.theme) delete root.dataset.theme; }
    else if (root.dataset.theme !== id) root.dataset.theme = id;
  }
  applyTheme(null);

  // ?scale=80 pins a size per Browser Source; otherwise the panel's overlay size applies. The screen layer never scales.
  var fixedScale = clampScale(parseInt(query.get("scale"), 10));
  var lastScale = null;
  function clampScale(v) { return isFinite(v) && v > 0 ? Math.min(150, Math.max(50, v)) : null; }
  function applyScale(v) {
    v = fixedScale || clampScale(v) || 100;
    if (v === lastScale) return;
    lastScale = v;
    stage.style.setProperty("--scale", String(v / 100));
  }
  applyScale(null);

  function text(node, value) {
    if (node.textContent !== value) node.textContent = value;
  }

  function optionRow(i) {
    var row = el.options.children[i];
    if (row) return row;
    row = document.createElement("li");
    row.className = "opt";
    row.innerHTML = '<span class="bar"></span><span class="num"></span><span class="name"></span><span class="pct"></span>';
    el.options.appendChild(row);
    return row;
  }

  function renderVote(v) {
    el.vote.hidden = v.phase === "Paused";
    if (v.phase === "Paused") return;

    var voting = v.phase === "Voting";
    el.options.hidden = !voting;
    el.between.hidden = voting;
    el.foot.hidden = !voting;
    el.clock.parentElement.hidden = v.phase === "Waiting";

    var secs = Math.max(0, Math.ceil(v.secondsLeft));
    text(el.clock, String(secs));
    el.clock.parentElement.classList.toggle("urgent", voting && secs <= 5);

    if (voting) {
      var opts = v.options || [];
      var top = 0;
      opts.forEach(function (o) { if (o.votes > top) top = o.votes; });
      lastOptionNames = opts.map(function (o) { return o.name; });
      while (el.options.children.length > opts.length) el.options.lastChild.remove();
      opts.forEach(function (o, i) {
        var row = optionRow(i);
        text(row.querySelector(".num"), String(o.number));
        text(row.querySelector(".name"), o.name);
        text(row.querySelector(".pct"), o.percent + "%");
        row.querySelector(".bar").style.width = "calc((100% - 52px) * " + (o.percent / 100) + ")";
        row.classList.toggle("lead", top > 0 && o.votes === top);
      });
    } else {
      var who = v.lastWinnerName ? "<b>" + escapeHtml(v.lastWinnerName) + "</b>" : "Chaos";
      var msg = v.phase === "Waiting" ? who + " is running" : "Next vote in " + secs + "s";
      if (el.between.innerHTML !== msg) el.between.innerHTML = msg;
    }
  }

  function flashWinner(name) {
    if (!name) return;
    text(el.winnerName, name);
    var idx = lastOptionNames.indexOf(name);
    el.winner.style.setProperty("--rarity", RARITY[idx >= 0 ? idx : RARITY.length - 1]);
    el.winner.hidden = true;
    void el.winner.offsetWidth; // restart the slam animation
    el.winner.hidden = false;
    clearTimeout(winnerTimer);
    winnerTimer = setTimeout(function () { el.winner.hidden = true; }, WINNER_MS);
  }

  function renderActive(list, shields, shieldKey) {
    var html = (list || []).map(function (a) {
      var queued = a.paused && a.secondsLeft === a.totalSeconds;
      var cls = "fx" + (queued ? " queued" : a.paused ? " paused" : "");
      var pct = a.totalSeconds > 0 ? Math.max(0, Math.min(100, (a.secondsLeft / a.totalSeconds) * 100)) : 0;
      var note = queued ? '<div class="fx-note">queued — waiting for next life</div>'
               : a.paused ? '<div class="fx-note">(paused)</div>'
               : a.note ? '<div class="fx-note">' + escapeHtml(a.note) + '</div>' : "";
      return '<li class="' + cls + '" data-id="' + escapeHtml(a.id) + '">' +
        '<div class="fx-row"><span class="fx-name">' + escapeHtml(a.name) + '</span>' +
        '<span class="fx-secs">' + Math.ceil(a.secondsLeft) + 's</span></div>' + note +
        '<div class="fx-track"><div class="fx-fill" style="width:' + pct.toFixed(1) + '%"></div></div></li>';
    }).join("");
    if (shields > 0) {
      html += '<li class="fx shield"><div class="fx-row"><span class="fx-name">Streamer&#39;s Shield' +
        (shields > 1 ? ' \u00d7' + shields : '') + '</span></div>' +
        (shieldKey ? '<div class="fx-note">' + escapeHtml(shieldKey) + ' ends an effect</div>' : '') + '</li>';
    }
    if (el.active.innerHTML !== html) el.active.innerHTML = html;
  }

  function escapeHtml(s) {
    return String(s).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }

  // ---------- case opening (Sens Roulette, Mystery Buy) ----------
  // The app sends the reel once per spin with its age and CaseReel's knots (CS2's tick times); the strip moves
  // linearly between them, so every item crosses the marker exactly when the game side ticks.
  var STRIDE = 112; // tile width 104 + gap 8, matches .case-item
  var caseEl = {
    box: document.getElementById("case"),
    title: document.getElementById("case-title"),
    strip: document.getElementById("case-strip"),
    result: document.getElementById("case-result"),
    note: document.getElementById("case-note"),
  };
  var caseNow = null; // { data, start }
  var caseFrame = 0;

  function casePosition(c, t) {
    var ts = c.knotTimes, ps = c.knotPositions;
    if (t <= 0) return 0;
    for (var i = 1; i < ts.length; i++) {
      if (t > ts[i]) continue;
      var span = ts[i] - ts[i - 1];
      return span <= 0 ? ps[i] : ps[i - 1] + (ps[i] - ps[i - 1]) * (t - ts[i - 1]) / span;
    }
    return ps[ps.length - 1];
  }

  function caseStep() {
    caseFrame = 0;
    if (!caseNow) return;
    var c = caseNow.data;
    var t = (performance.now() - caseNow.start) / 1000;
    var half = caseEl.strip.parentNode.clientWidth / 2;
    var x = half - (casePosition(c, t) * STRIDE + STRIDE / 2) + 4;
    caseEl.strip.style.transform = "translate3d(" + x.toFixed(1) + "px,0,0)";
    var landed = t >= c.spinSeconds;
    if (landed !== caseEl.box.classList.contains("landed")) caseEl.box.classList.toggle("landed", landed);
    if (!landed) caseFrame = requestAnimationFrame(caseStep);
  }

  function renderCase(c) {
    if (!c) {
      if (caseNow) { caseNow = null; caseEl.box.hidden = true; caseEl.box.classList.remove("landed"); }
      return;
    }
    text(caseEl.note, c.note || "");
    caseEl.note.hidden = !c.note;
    if (caseNow && caseNow.data.key === c.key) return;
    caseNow = { data: c, start: performance.now() - c.elapsed * 1000 };
    text(caseEl.title, c.title);
    text(caseEl.result, c.result);
    caseEl.box.style.setProperty("--rarity", "var(--r-" + c.winnerRarity + ")");
    caseEl.strip.innerHTML = c.items.map(function (it, i) {
      // Effect names (Mystery Effect) are longer than weapons and multipliers: smaller type so they fit the tile.
      var size = it.label.length > 13 ? " xs" : it.label.length > 7 ? " sm" : "";
      return '<div class="case-item r-' + escapeHtml(it.rarity) + size + (i === c.winner ? " win" : "") + '">' +
        '<span>' + escapeHtml(it.label) + "</span></div>";
    }).join("");
    caseEl.box.classList.remove("landed");
    caseEl.box.hidden = false;
    if (!caseFrame) caseFrame = requestAnimationFrame(caseStep);
  }

  // ---------- screen effects ----------
  // The same pictures the app draws over the game (/screen/kind/seed/step.png), faded exactly like there.
  // Keep screenAlpha in step with ScreenLook.Alpha in ScreenFx.cs. ?screen=0 turns them off for one Browser Source.
  var screenOff = query.get("screen") === "0";
  var screenBox = document.getElementById("screen");
  var screenLayers = {};   // key -> { img, kind, shownAt }
  var screenFrame = 0;

  function screenAlpha(kind, t) {
    t = Math.max(0, t);
    switch (kind) {
      case "Tunnel": return Math.min(1, t / 0.6);
      case "Blinding": return t < 0.15 ? t / 0.15 * 0.95 : 0.35 + 0.6 * Math.exp(-(t - 0.15) / 2.5);
      case "Sleepy":
        var p = t % 4.2;
        if (p < 2.4) return 0;
        if (p < 3.2) return (p - 2.4) / 0.8;
        if (p < 3.6) return 1;
        return 1 - (p - 3.6) / 0.6;
      case "LowHealth":
        var q = t % 0.85;
        var beat = Math.exp(-Math.pow((q - 0.2) / 0.1, 2)) + 0.6 * Math.exp(-Math.pow((q - 0.45) / 0.1, 2));
        return Math.min(1, t / 0.3) * (0.5 + 0.5 * Math.min(1, beat));
      case "Mud": return Math.min(1, t / 0.15);
      case "NightVision": return Math.min(1, t / 0.4);
      case "Update":
        var u = t % 6;
        if (u < 0.5) return u / 0.5 * 0.97;
        if (u < 3.6) return 0.97;
        if (u < 4.4) return 0.97 * (1 - (u - 3.6) / 0.8);
        return 0;
      case "Cinema": return Math.min(1, t / 0.8);
      case "Snow": case "Rain": return Math.min(1, t / 1.0);
      default: return 1;
    }
  }

  function screenStep() {
    screenFrame = 0;
    var now = performance.now();
    var any = false;
    Object.keys(screenLayers).forEach(function (key) {
      var l = screenLayers[key];
      if (!l.img.complete) { any = true; return; } // fade in once the picture is there
      l.img.style.opacity = screenAlpha(l.kind, (now - l.shownAt) / 1000).toFixed(3);
      any = true;
    });
    if (any) screenFrame = requestAnimationFrame(screenStep);
  }

  // Quick-time event: a picture from the app, fetched again whenever it changes (the timer in tenths). The next one
  // is loaded off-screen and swapped in, so the panel never blinks.
  var qteImg = document.getElementById("qte");
  var qteKey = null;
  function renderQte(q) {
    if (!q) { qteImg.hidden = true; qteKey = null; return; }
    var key = [q.id, q.state, q.prompt, q.typed, q.count, Math.ceil(q.timeLeft * 10)].join("|");
    if (key === qteKey) return;
    qteKey = key;
    var next = new Image();
    next.onload = function () { if (qteKey === key) { qteImg.src = next.src; qteImg.hidden = false; } };
    next.src = "/qte.png?k=" + encodeURIComponent(key);
  }

  // Ad Break: the app streams the playing video (with its "Skip ad" box) as MJPEG; a new ad gets a new stream.
  var adImg = document.getElementById("ad");
  var adSerial = null;
  function renderAd(a) {
    if (!a || screenOff) {
      if (adSerial !== null) { adImg.hidden = true; adImg.removeAttribute("src"); adSerial = null; }
      return;
    }
    if (a.serial === adSerial) return;
    adSerial = a.serial;
    adImg.src = "/ad.mjpg?n=" + a.serial;
    adImg.hidden = false;
  }

  function renderScreen(list) {
    if (screenOff) list = [];
    var seen = {};
    (list || []).forEach(function (s) {
      seen[s.key] = true;
      if (screenLayers[s.key]) return;
      // A new step of the same layer (one more pop-up ad) keeps its fade clock.
      var prior = Object.keys(screenLayers).map(function (k) { return screenLayers[k]; })
        .filter(function (l) { return l.id === s.id; })[0];
      var img = new Image();
      img.alt = "";
      img.src = "/screen/" + s.kind + "/" + s.seed + "/" + s.step + ".png";
      screenBox.appendChild(img);
      screenLayers[s.key] = { img: img, kind: s.kind, id: s.id, shownAt: performance.now() - s.elapsed * 1000 };
      if (prior) img.style.opacity = prior.img.style.opacity;
    });
    Object.keys(screenLayers).forEach(function (key) {
      if (seen[key]) return;
      var l = screenLayers[key];
      // Replaced by its next step: wait until that picture is loaded so the ads don't blink.
      var next = Object.keys(screenLayers).filter(function (k) { return k !== key && screenLayers[k].id === l.id && seen[k]; })[0];
      if (next && !screenLayers[next].img.complete) return;
      l.img.remove();
      delete screenLayers[key];
    });
    if (!screenFrame && Object.keys(screenLayers).length) screenFrame = requestAnimationFrame(screenStep);
  }

  function render(state) {
    applyTheme(state.status && state.status.overlayTheme);
    applyScale(state.status && state.status.overlayScale);
    renderScreen(state.screen);
    renderQte(state.qte);
    renderAd(state.ad);
    renderCase(state.case);
    var v = state.vote;
    // Waiting can last a single 50 ms tick (one-shot audio effects) while frames come every 200 ms, so
    // flash on any exit from Voting to Waiting or Cooldown, once per winner.
    var leftVoting = lastPhase === "Voting" && (v.phase === "Waiting" || v.phase === "Cooldown");
    if (leftVoting && v.lastWinnerName && v.lastWinnerName !== lastFlashed) {
      lastFlashed = v.lastWinnerName;
      flashWinner(v.lastWinnerName);
    }
    lastPhase = v.phase;
    renderVote(v);
    renderActive(state.active, state.shields, state.shieldKey);
  }
  window.chaosRender = render; // handy for checking the layout from devtools

  function connect() {
    var ws = new WebSocket((location.protocol === "https:" ? "wss://" : "ws://") + location.host + "/ws");
    ws.onmessage = function (e) {
      try { render(JSON.parse(e.data)); } catch (err) { console.error(err); }
    };
    ws.onclose = function () { setTimeout(connect, 2000); };
    ws.onerror = function () { ws.close(); };
  }
  if (location.protocol !== "file:") connect();
})();
