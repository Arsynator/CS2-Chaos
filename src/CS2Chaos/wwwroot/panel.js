// CS2 Chaos control panel. Vanilla JS, no dependencies.
(function () {
  "use strict";

  var CATEGORIES = ["Block", "Force", "Mouse", "Screen", "Qte", "Audio", "Meta", "Challenge"];
  var GROUP_NAMES = { Block: "Blocked controls", Force: "Forced actions", Mouse: "Mouse and aim", Screen: "Screen effects",
    Qte: "Quick-time events (fail = disconnect)", Audio: "Fake sounds", Meta: "Rules about other effects", Challenge: "Streamer challenges" };
  var $ = function (id) { return document.getElementById(id); };

  var settings = null;      // last settings object loaded from / saved to the server
  var fxSignature = "";     // re-render the effects table only when its data changes
  var form = $("settings");

  // ---------- helpers ----------
  function esc(s) {
    return String(s == null ? "" : s).replace(/[&<>"']/g, function (c) {
      return { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c];
    });
  }

  function api(method, path, body) {
    var opts = { method: method, headers: {} };
    if (body !== undefined) {
      opts.headers["Content-Type"] = "application/json";
      opts.body = JSON.stringify(body);
    }
    return fetch(path, opts).then(function (r) {
      return r.text().then(function (t) {
        var data = null;
        try { data = t ? JSON.parse(t) : null; } catch (e) { data = null; }
        if (!r.ok) throw new Error((data && data.error) || ("HTTP " + r.status));
        return data;
      });
    });
  }

  function setText(el, value) { if (el.textContent !== value) el.textContent = value; }
  function setHtml(el, value) { if (el.innerHTML !== value) el.innerHTML = value; }

  function showMsg(el, value) {
    el.hidden = !value;
    setText(el, value || "");
  }

  function light(id, on, offState) {
    var li = $(id);
    var cls = "light " + (on ? "on" : (offState || "off"));
    if (li.className !== cls) li.className = cls;
  }

  // ---------- state rendering ----------
  function renderStatus(s) {
    light("st-twitch", s.twitchConnected);
    light("st-gsi", s.gsiConnected);
    light("st-hooks", s.hooksActive);
    light("st-fg", s.cs2Foreground, "idle");
    setText($("st-binds"), s.bindFile ? "Read from " + s.bindFile : "No bind file found yet.");
    renderCommandKey(s);
    showMsg($("st-binderr"), s.bindError);
    showMsg($("st-sound"), s.soundWarning);
    showMsg($("st-error"), s.lastError);
  }

  // The note under the buttons: the last thing the user did, else what to do next.
  var cmdNote = "", cmdNoteAt = 0, cmdSig = "";
  function setCmdNote(text) { cmdNote = text; cmdNoteAt = Date.now(); cmdSig = ""; }
  function renderCommandKey(s) {
    // A note about what the user just did goes stale after ~10 s or when the status moves on.
    var sig = [s.commandKeyInstalled, s.commandKeyTested, s.commandKeyConfirmed, s.commandKeyReady].join();
    if (cmdNote && !cmdSig) cmdSig = sig; // first render after the note was set: its baseline
    if (cmdNote && (Date.now() - cmdNoteAt > 10000 || sig !== cmdSig)) cmdNote = "";
    light("st-cmd", s.commandKeyReady, s.commandKeyInstalled ? "idle" : "off");
    $("st-cmd").title = s.commandKeyReady ? "Ready" : (s.commandKeyReason || "Not set up");
    $("btn-cmd-test").disabled = !s.commandKeyInstalled;
    var ok = $("btn-cmd-ok");
    ok.disabled = !s.commandKeyTested || !!s.commandKeyConfirmed;
    ok.className = "btn" + (s.commandKeyTested && !s.commandKeyConfirmed ? " go" : "");
    $("btn-cmd-install").className = "btn" + (s.commandKeyInstalled ? "" : " go");
    var line = s.commandKeyLine || "";
    $("cmd-copy").hidden = !(s.commandKeyInstalled && line);
    if ($("cmd-line").value !== line) $("cmd-line").value = line;

    var note = cmdNote;
    if (!note) {
      if (s.commandKeyReady) note = "Ready.";
      else if (!s.commandKeyInstalled) note = "Press Install. It writes one small file into CS2's cfg folder.";
      else if (s.commandKeyConfirmed && s.commandKeyReason) note = "Not available: " + s.commandKeyReason + ".";
      else if (s.commandKeyTested) note = "Test sent. If your crosshair turned red, press It worked; otherwise check the line was pasted and try Test again.";
      else note = "Paste the line into CS2's console and press Enter, then press Test with CS2 in front. Your crosshair turns red for 2 seconds.";
    }
    if (s.pendingCommands > 0) note += " " + s.pendingCommands + " waiting to be sent.";
    setText($("cmd-msg"), note);
  }

  function cmdAction(path, busy, done) {
    setCmdNote(busy);
    api("POST", path)
      .then(function (r) { setCmdNote(done); return r; })
      .catch(function (e) { setCmdNote(e.message); });
  }
  $("btn-cmd-install").addEventListener("click", function () {
    setCmdNote("Installing…");
    api("POST", "/api/console/install")
      .then(function (r) { setCmdNote("Written to " + r.path + ". Paste the line below into CS2's console and press Enter."); })
      .catch(function (e) { setCmdNote("Could not install: " + e.message); });
  });
  $("btn-cmd-test").addEventListener("click", function () {
    cmdAction("/api/console/test", "Sending the test…", "Test sent. Switch to CS2: your crosshair turns red for 2 seconds. If it did, press It worked.");
  });
  $("btn-cmd-ok").addEventListener("click", function () {
    cmdAction("/api/console/confirm", "Saving…", "");
  });

  function renderNow(v, active) {
    var secs = Math.max(0, Math.ceil(v.secondsLeft));
    var phase, clock = null;
    switch (v.phase) {
      case "Voting": phase = "Chat is voting"; clock = secs; break;
      case "Waiting": phase = esc(v.lastWinnerName || "Winner") + " <small>running, next vote when it ends</small>"; break;
      case "Cooldown": phase = "Break <small>next vote soon</small>"; clock = secs; break;
      default: phase = "Paused" + (v.pausedReason ? " <small>" + esc(v.pausedReason) + "</small>" : " <small>press Start voting to begin</small>");
    }
    setHtml($("phase"), phase);
    var c = $("clock");
    c.hidden = clock === null;
    if (clock !== null) {
      setText(c, String(clock));
      c.classList.toggle("urgent", v.phase === "Voting" && clock <= 5);
    }

    var opts = v.phase === "Voting" ? (v.options || []) : [];
    var top = opts.reduce(function (m, o) { return Math.max(m, o.votes); }, 0);
    setHtml($("vote-list"), opts.map(function (o) {
      var lead = top > 0 && o.votes === top;
      return '<li class="opt' + (lead ? " lead" : "") + '"><span class="bar" style="width:calc((100% - 38px) * ' + (o.percent / 100) + ')"></span>' +
        '<span class="num">' + o.number + '</span><span class="name">' + esc(o.name) + '</span>' +
        '<span class="pct" title="' + o.votes + ' votes">' + o.percent + "%</span></li>";
    }).join(""));

    var badge = $("tab-live-n");
    badge.hidden = !(active || []).length;
    setText(badge, String((active || []).length));
    setHtml($("active-list"), (active || []).length === 0
      ? '<li class="empty">Nothing running right now</li>'
      : active.map(function (a) {
        var queued = a.paused && a.secondsLeft === a.totalSeconds;
        var cls = queued ? "queued" : a.paused ? "paused" : "";
        var tail = queued ? "waiting" : Math.ceil(a.secondsLeft) + "s" + (a.paused ? " paused" : "");
        var pct = a.totalSeconds > 0 ? Math.max(0, Math.min(100, a.secondsLeft / a.totalSeconds * 100)) : 0;
        var label = esc(a.name) + (a.note && !a.paused ? " <small>" + esc(a.note) + "</small>" : "");
        return '<li class="' + cls + '"><span>' + label + '</span><span class="t">' + tail + "</span>" +
          '<span class="fill" style="width:' + pct.toFixed(1) + '%"></span></li>';
      }).join(""));
  }

  function renderEffects(effects) {
    var onCount = effects.filter(function (e) { return e.enabled; }).length;
    setText($("tab-fx-n"), effects.length ? onCount + "/" + effects.length : "");
    var sig = JSON.stringify(effects);
    if (sig === fxSignature) return;
    // Do not rebuild under the user's cursor while they edit a duration.
    var focused = document.activeElement;
    if (focused && $("fx-groups").contains(focused) && focused.type === "number") return;
    fxSignature = sig;

    var groups = {};
    effects.forEach(function (e) { (groups[e.category] = groups[e.category] || []).push(e); });
    var order = CATEGORIES.concat(Object.keys(groups).filter(function (c) { return CATEGORIES.indexOf(c) < 0; }));

    setHtml($("fx-groups"), order.filter(function (c) { return groups[c]; }).map(function (c) {
      var on = groups[c].filter(function (e) { return e.enabled; }).length;
      var shut = !!fxCollapsed[c];
      return '<div class="fx-group' + (shut ? " shut" : "") + '" data-cat="' + esc(c) + '"><h3>' +
        '<button class="fx-fold" data-act="fold" aria-expanded="' + !shut + '">' + esc(GROUP_NAMES[c] || c) +
        '<span class="n">' + on + " of " + groups[c].length + ' on</span></button>' +
        '<span class="fx-bulk"><button class="link" data-act="all-on">All on</button><button class="link" data-act="all-off">All off</button></span>' +
        '</h3><ul class="fx-list">' +
        groups[c].map(function (e) {
          return '<li class="fx-row' + (e.enabled ? "" : " off") + '" data-id="' + esc(e.id) + '" data-find="' + esc((e.name + " " + e.id).toLowerCase()) + '">' +
            '<input class="sw" type="checkbox" data-act="enable" aria-label="Allow ' + esc(e.name) + ' in votes"' + (e.enabled ? " checked" : "") + ">" +
            '<span><span class="fx-name">' + esc(e.name) + "</span>" +
            (e.unavailableReason ? '<span class="why">' + esc(e.unavailableReason) + "</span>" : "") + "</span>" +
            '<input type="number" data-act="duration" min="1" max="120" step="1" title="Duration in seconds" aria-label="' + esc(e.name) + ' duration in seconds" value="' + e.durationSeconds + '">' +
            '<button class="btn fire" data-act="fire" title="Run it now"' + (e.unavailableReason ? " disabled" : "") + ">Fire</button></li>";
        }).join("") + "</ul></div>";
    }).join(""));
    filterEffects();
  }

  // ---------- effects: find, show on/off, fold groups ----------
  var fxCollapsed = {};
  try { fxCollapsed = JSON.parse(localStorage.getItem("cs2chaos.fxFolded") || "{}") || {}; } catch (e) { fxCollapsed = {}; }

  function fxShow() {
    var c = $("fx-show").querySelector("input:checked");
    return c ? c.value : "all";
  }

  // Hides rows that don't match the search or the on/off choice; a search opens folded groups.
  function filterEffects() {
    var q = $("fx-search").value.trim().toLowerCase();
    var show = fxShow();
    var shown = 0;
    Array.prototype.forEach.call($("fx-groups").querySelectorAll(".fx-group"), function (g) {
      var n = 0;
      Array.prototype.forEach.call(g.querySelectorAll(".fx-row"), function (r) {
        var on = !r.classList.contains("off");
        var hit = (!q || r.dataset.find.indexOf(q) >= 0) && (show === "all" || (show === "on") === on);
        r.hidden = !hit;
        if (hit) n++;
      });
      g.hidden = n === 0;
      g.classList.toggle("searching", !!q);
      shown += n;
    });
    var none = $("fx-none");
    none.hidden = shown > 0 || !$("fx-groups").children.length;
    setText(none, q ? "No effect matches \u201c" + $("fx-search").value.trim() + "\u201d." : show === "on" ? "Every effect is switched off." : "Every effect is switched on.");
  }
  $("fx-search").addEventListener("input", filterEffects);
  $("fx-search").addEventListener("keydown", function (ev) { if (ev.key === "Escape") { this.value = ""; filterEffects(); } });
  $("fx-show").addEventListener("change", filterEffects);

  function countGroup(g) {
    var rows = g.querySelectorAll(".fx-row");
    var on = Array.prototype.filter.call(rows, function (r) { return !r.classList.contains("off"); }).length;
    setText(g.querySelector(".n"), on + " of " + rows.length + " on");
  }

  // ---------- views (tabs in a narrow window such as an OBS dock; a wide window shows everything) ----------
  var VIEWS = ["live", "fx", "setup"];
  function showView(v, focus) {
    if (VIEWS.indexOf(v) < 0) v = "live";
    document.body.dataset.view = v;
    Array.prototype.forEach.call(document.querySelectorAll(".views [role=tab]"), function (t) {
      var on = t.dataset.view === v;
      t.setAttribute("aria-selected", String(on));
      t.tabIndex = on ? 0 : -1;
      if (on && focus) t.focus();
    });
    try { localStorage.setItem("cs2chaos.view", v); } catch (e) { /* private mode */ }
  }
  var views = document.querySelector(".views");
  views.addEventListener("click", function (ev) {
    var t = ev.target.closest("[role=tab]");
    if (t) showView(t.dataset.view);
  });
  views.addEventListener("keydown", function (ev) {
    var i = VIEWS.indexOf(document.body.dataset.view);
    if (ev.key === "ArrowRight") showView(VIEWS[(i + 1) % VIEWS.length], true);
    else if (ev.key === "ArrowLeft") showView(VIEWS[(i + VIEWS.length - 1) % VIEWS.length], true);
    else return;
    ev.preventDefault();
  });
  var savedView = null;
  try { savedView = localStorage.getItem("cs2chaos.view"); } catch (e) { /* private mode */ }
  showView(savedView || "live");

  // ---------- theme ----------
  var THEMES = { chaos: "Chaos", cs2: "CS2 menu" };
  var themePending = null;   // a theme picked here, until the server echoes it back
  var themeMenu = $("theme-menu");
  var themeBtn = $("btn-theme");

  function applyTheme(id) {
    if (!THEMES[id]) id = "chaos";
    if (id === "chaos") delete document.documentElement.dataset.theme;
    else document.documentElement.dataset.theme = id;
    try { localStorage.setItem("cs2chaos.theme", id); } catch (e) { /* private mode */ }
    Array.prototype.forEach.call(themeMenu.querySelectorAll("[data-theme-id]"), function (b) {
      b.setAttribute("aria-checked", String(b.dataset.themeId === id));
    });
    themeBtn.textContent = "Theme: " + THEMES[id];
  }

  function closeThemeMenu() {
    themeMenu.hidden = true;
    themeBtn.setAttribute("aria-expanded", "false");
  }

  themeBtn.addEventListener("click", function (ev) {
    ev.stopPropagation();
    var open = themeMenu.hidden;
    themeMenu.hidden = !open;
    themeBtn.setAttribute("aria-expanded", String(open));
    if (open) themeMenu.querySelector('[aria-checked="true"]').focus();
  });
  themeMenu.addEventListener("click", function (ev) {
    var b = ev.target.closest("[data-theme-id]");
    if (!b) return;
    var id = b.dataset.themeId;
    applyTheme(id);
    closeThemeMenu();
    themeBtn.focus();
    if (!settings) return;
    settings.theme = id;
    themePending = { id: id, until: Date.now() + 4000 };
    saveEffects(); // saves the whole settings object, theme included
  });
  document.addEventListener("click", function (ev) {
    if (!themeMenu.hidden && !ev.target.closest(".theme-pick")) closeThemeMenu();
  });
  document.addEventListener("keydown", function (ev) {
    if (ev.key === "Escape" && !themeMenu.hidden) { closeThemeMenu(); themeBtn.focus(); }
  });

  function syncTheme(id) {
    if (!id) return;
    if (themePending) {
      if (id !== themePending.id && Date.now() < themePending.until) return; // our save hasn't landed yet
      themePending = null;
    }
    if (settings) settings.theme = id; // keep later settings saves from reverting a change made in the tray
    if (document.documentElement.dataset.theme !== id && !(id === "chaos" && !document.documentElement.dataset.theme)) applyTheme(id);
  }

  applyTheme(document.documentElement.dataset.theme || "chaos");

  // ---------- overlay look (separate from the panel theme: viewers see it) ----------
  var overlayPending = null;
  var overlayPick = $("overlay-theme");

  function showOverlayTheme(id) {
    if (!THEMES[id]) id = "chaos";
    Array.prototype.forEach.call(overlayPick.querySelectorAll("input"), function (i) { i.checked = i.value === id; });
  }
  overlayPick.addEventListener("change", function (ev) {
    var id = ev.target.value;
    if (!settings || !THEMES[id]) return;
    settings.overlayTheme = id;
    overlayPending = { id: id, until: Date.now() + 4000 };
    saveEffects();
  });
  $("screen-on-overlay").addEventListener("change", function () {
    if (!settings) return;
    settings.screenOnOverlay = this.checked;
    saveEffects(); // saves the whole settings object
  });

  var scaleInput = $("overlay-scale");
  var scalePending = null;
  function showScale(v) { $("scale-out").textContent = v + "%"; }
  scaleInput.addEventListener("input", function () {
    showScale(this.value);
    scalePending = { v: +this.value, until: Date.now() + 4000 };
  });
  scaleInput.addEventListener("change", function () {
    if (!settings) return;
    settings.overlayScale = +this.value;
    scalePending = { v: +this.value, until: Date.now() + 4000 };
    saveEffects(); // saves the whole settings object; the overlay resizes live
  });
  function syncOverlayScale(v) {
    if (!v) return;
    if (scalePending) {
      if (v !== scalePending.v && Date.now() < scalePending.until) return; // still dragging or our save hasn't landed
      scalePending = null;
    }
    if (settings) settings.overlayScale = v;
    if (+scaleInput.value !== v) scaleInput.value = v;
    showScale(v);
  }

  function syncOverlayTheme(id) {
    if (!id) return;
    if (overlayPending) {
      if (id !== overlayPending.id && Date.now() < overlayPending.until) return;
      overlayPending = null;
    }
    if (settings) settings.overlayTheme = id;
    showOverlayTheme(id);
  }

  function render(state) {
    syncTheme(state.status && state.status.theme);
    syncOverlayTheme(state.status && state.status.overlayTheme);
    syncOverlayScale(state.status && state.status.overlayScale);
    renderStatus(state.status);
    renderNow(state.vote, state.active);
    renderEffects(state.effects || []);
  }
  window.chaosRender = render; // handy for checking the layout from devtools

  // ---------- effects table actions ----------
  function effectSetting(id) {
    settings.effects = settings.effects || {};
    var s = settings.effects[id] || { enabled: true, durationSeconds: null };
    settings.effects[id] = s;
    return s;
  }

  function saveEffects() {
    if (!settings) return Promise.resolve();
    return api("PUT", "/api/settings", settings).catch(function (e) { alert("Could not save effect settings: " + e.message); });
  }

  $("fx-groups").addEventListener("change", function (ev) {
    var t = ev.target;
    var row = t.closest(".fx-row[data-id]");
    if (!row || !settings) return;
    var s = effectSetting(row.dataset.id);
    if (t.dataset.act === "enable") {
      s.enabled = t.checked;
      row.classList.toggle("off", !t.checked);
    } else if (t.dataset.act === "duration") {
      var n = parseFloat(t.value);
      s.durationSeconds = isFinite(n) && n > 0 ? n : null;
    } else return;
    countGroup(row.closest(".fx-group"));
    filterEffects();
    saveEffects();
  });

  $("fx-groups").addEventListener("click", function (ev) {
    var g = ev.target.closest(".fx-group");
    var act = ev.target.closest("button[data-act]");
    if (g && act && act.dataset.act === "fold") {
      var shut = g.classList.toggle("shut");
      act.setAttribute("aria-expanded", String(!shut));
      if (shut) fxCollapsed[g.dataset.cat] = true; else delete fxCollapsed[g.dataset.cat];
      try { localStorage.setItem("cs2chaos.fxFolded", JSON.stringify(fxCollapsed)); } catch (e) { /* private mode */ }
      return;
    }
    if (g && act && (act.dataset.act === "all-on" || act.dataset.act === "all-off")) {
      if (!settings) return;
      var want = act.dataset.act === "all-on";
      // only the rows on screen: a search or filter narrows what "all" means
      Array.prototype.forEach.call(g.querySelectorAll(".fx-row:not([hidden])"), function (r) {
        effectSetting(r.dataset.id).enabled = want;
        r.classList.toggle("off", !want);
        r.querySelector(".sw").checked = want;
      });
      countGroup(g);
      filterEffects();
      saveEffects();
      return;
    }
    var b = ev.target.closest("button[data-act='fire']");
    if (!b) return;
    var id = b.closest(".fx-row[data-id]").dataset.id;
    b.disabled = true;
    api("POST", "/api/effects/" + encodeURIComponent(id) + "/fire")
      .then(function (r) {
        b.textContent = r.result === "Started" ? "Fired" : r.result === "Queued" ? "Waiting" : "Can't";
        b.title = r.result;
        if (r.result === "Started" || r.result === "Queued") b.classList.add("done");
      })
      .catch(function (e) { b.textContent = "Error"; b.title = e.message; })
      .then(function () {
        setTimeout(function () { b.textContent = "Fire"; b.title = "Run it now"; b.classList.remove("done"); b.disabled = false; }, 1200);
      });
  });

  // ---------- voting controls ----------
  function wire(id, path) {
    $(id).addEventListener("click", function () {
      api("POST", path).catch(function (e) { alert(e.message); });
    });
  }
  wire("btn-start", "/api/vote/start");
  wire("btn-pause", "/api/vote/pause");
  wire("btn-skip", "/api/vote/skip");
  $("btn-stop").addEventListener("click", function () {
    var b = $("btn-stop");
    b.classList.add("flash");
    setTimeout(function () { b.classList.remove("flash"); }, 400);
    api("POST", "/api/effects/stop-all").catch(function (e) { alert("STOP ALL failed: " + e.message); });
  });

  // ---------- settings form ----------
  function fillForm(s) {
    form.channel.value = s.channel || "";
    if (!s.channel) { $("settings-block").open = true; showView("setup"); } // first run: the channel must be set before anything works
    form.voteSeconds.value = s.voteSeconds;
    form.cooldownSeconds.value = s.cooldownSeconds;
    form.waitUntilAlive.checked = !!s.waitUntilAlive;
    form.waitForEffects.checked = !!s.waitForEffects;
    form.panicKey.value = s.panicKey || "";
    form.commandKey.value = s.commandKey || "";
    form.shieldKey.value = s.shieldKey || "";
    form.maxDisconnectsPerMatch.value = String(s.maxDisconnectsPerMatch == null ? 1 : s.maxDisconnectsPerMatch);
    form.adVideosFolder.value = s.adVideosFolder || "";
    form.soundVolume.value = s.soundVolume;
    $("vol-out").textContent = Math.round(s.soundVolume * 100) + "%";
    form.bindFileOverride.value = s.bindFileOverride || "";
    selectDevice(s.soundDeviceId || "");
  }

  function selectDevice(id) {
    var sel = form.soundDeviceId;
    if (id && !Array.prototype.some.call(sel.options, function (o) { return o.value === id; })) {
      var o = document.createElement("option");
      o.value = id;
      o.textContent = "Saved device (not found)";
      sel.appendChild(o);
    }
    sel.value = id;
  }

  function loadSettings() {
    return api("GET", "/api/settings").then(function (s) {
      settings = s; fillForm(s); syncTheme(s.theme); syncOverlayTheme(s.overlayTheme);
      $("screen-on-overlay").checked = s.screenOnOverlay !== false;
      syncOverlayScale(s.overlayScale || 100);
    });
  }

  function loadDevices() {
    return api("GET", "/api/audio-devices").then(function (list) {
      var sel = form.soundDeviceId;
      sel.innerHTML = '<option value="">System default</option>' + (list || []).map(function (d) {
        return '<option value="' + esc(d.id) + '">' + esc(d.name) + "</option>";
      }).join("");
      if (settings) selectDevice(settings.soundDeviceId || "");
    }).catch(function () { /* keep the default option */ });
  }

  form.soundVolume.addEventListener("input", function () {
    $("vol-out").textContent = Math.round(form.soundVolume.value * 100) + "%";
  });

  form.addEventListener("submit", function (ev) {
    ev.preventDefault();
    if (!settings) return;
    var next = Object.assign({}, settings, {
      channel: form.channel.value.trim(),
      voteSeconds: parseInt(form.voteSeconds.value, 10) || settings.voteSeconds,
      cooldownSeconds: isFinite(parseInt(form.cooldownSeconds.value, 10)) ? parseInt(form.cooldownSeconds.value, 10) : settings.cooldownSeconds,
      waitUntilAlive: form.waitUntilAlive.checked,
      waitForEffects: form.waitForEffects.checked,
      panicKey: form.panicKey.value.trim() || settings.panicKey,
      commandKey: form.commandKey.value.trim() || settings.commandKey,
      shieldKey: form.shieldKey.value.trim(),
      maxDisconnectsPerMatch: parseInt(form.maxDisconnectsPerMatch.value, 10),
      adVideosFolder: form.adVideosFolder.value.trim() || null,
      soundDeviceId: form.soundDeviceId.value || null,
      soundVolume: parseFloat(form.soundVolume.value),
      bindFileOverride: form.bindFileOverride.value.trim() || null,
    });
    var msg = $("save-msg");
    msg.textContent = "Saving…";
    api("PUT", "/api/settings", next)
      .then(function () { msg.textContent = "Saved"; setCmdNote(""); return loadSettings(); })
      .then(loadBinds)
      .catch(function (e) { msg.textContent = "Not saved: " + e.message; });
  });

  // ---------- GSI + binds ----------
  $("btn-gsi").addEventListener("click", function () {
    var m = $("gsi-msg");
    m.textContent = "Writing config…";
    api("POST", "/api/gsi/install")
      .then(function (r) { m.textContent = "Written to " + r.path; })
      .catch(function (e) { m.textContent = "Could not set up GSI: " + e.message; });
  });

  function loadBinds() {
    return api("GET", "/api/binds").then(function (b) {
      setText($("binds-file"), b.file ? "" : "No bind file found. Point to it under Settings, Bind file.");
      var actions = b.actions || {};
      var rows = Object.keys(actions).sort().map(function (a) {
        return "<tr><td>" + esc(a) + "</td><td>" + esc((actions[a] || []).join(", ")) + "</td></tr>";
      });
      setHtml($("binds-body"), rows.join("") || '<tr><td colspan="2" class="empty">No binds detected</td></tr>');
    }).catch(function (e) { setText($("binds-file"), "Could not read binds: " + e.message); });
  }
  $("binds-block").addEventListener("toggle", function () { if (this.open) loadBinds(); });

  // ---------- copy buttons ----------
  function wireCopy(inputId, btnId) {
    $(btnId).addEventListener("click", function () {
      var b = $(btnId), i = $(inputId);
      var done = function () { b.textContent = "Copied"; setTimeout(function () { b.textContent = "Copy"; }, 1200); };
      var fallback = function () {
        i.select();
        try { document.execCommand("copy"); done(); } catch (e) { b.textContent = "Press Ctrl+C"; }
      };
      if (navigator.clipboard && window.isSecureContext) navigator.clipboard.writeText(i.value).then(done, fallback);
      else fallback();
    });
  }
  $("overlay-url").value = location.origin + "/overlay.html";
  wireCopy("overlay-url", "btn-copy");
  wireCopy("cmd-line", "btn-cmd-copy");

  // ---------- live connection ----------
  function connect() {
    var conn = $("conn");
    var ws = new WebSocket((location.protocol === "https:" ? "wss://" : "ws://") + location.host + "/ws");
    ws.onopen = function () {
      conn.className = "conn on"; conn.textContent = "live";
      if (!settings) loadSettings().then(loadDevices).catch(function () {});
    };
    ws.onmessage = function (e) {
      try { render(JSON.parse(e.data)); } catch (err) { console.error(err); }
    };
    ws.onclose = function () {
      conn.className = "conn off"; conn.textContent = "offline, retrying";
      setTimeout(connect, 2000);
    };
    ws.onerror = function () { ws.close(); };
  }

  if (location.protocol !== "file:") {
    loadSettings().then(loadDevices).catch(function () {});
    connect();
  }
})();
