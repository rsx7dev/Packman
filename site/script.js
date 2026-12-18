/* Packman website. No dependencies, no build step. */
(function () {
  'use strict';

  // ── Settings ──────────────────────────────────────────────────────────────
  var REPO = 'rsx7dev/Packman';
  // Leave empty to link the newest GitHub Release. Set a URL to serve the zip from somewhere else.
  var DOWNLOAD_URL = '';

  var root = document.documentElement;
  var reduced = matchMedia('(prefers-reduced-motion: reduce)').matches;
  var $ = function (s, el) { return (el || document).querySelector(s); };
  var $$ = function (s, el) { return Array.prototype.slice.call((el || document).querySelectorAll(s)); };

  /** Calls fn(true/false) as el enters and leaves the viewport. */
  function watch(el, fn, threshold) {
    if (!('IntersectionObserver' in window)) { fn(true); return; }
    new IntersectionObserver(function (entries) {
      entries.forEach(function (e) { fn(e.isIntersecting); });
    }, { threshold: threshold || 0.25 }).observe(el);
  }

  // ── Theme ─────────────────────────────────────────────────────────────────
  function paintShots() {
    var theme = root.dataset.theme;
    $$('img[data-shot]').forEach(function (img) {
      var src = 'assets/shots/' + img.dataset.shot + '-' + theme + '.webp';
      if (img.getAttribute('src') !== src) img.setAttribute('src', src);
    });
    // A recording has a WebM and an MP4 source and a poster, each in both themes.
    $$('video[data-clip]').forEach(function (video) {
      var base = 'assets/shots/' + video.dataset.clip + '-' + theme;
      if (video.getAttribute('poster') === base + '.webp') return;
      var playing = !video.paused;
      video.setAttribute('poster', base + '.webp');
      $$('source', video).forEach(function (s) {
        s.setAttribute('src', base + (s.type === 'video/webm' ? '.webm' : '.mp4'));
      });
      video.load();
      if (playing) video.play().catch(function () {});
    });
  }
  paintShots();

  $('#theme-toggle').addEventListener('click', function (ev) {
    var next = root.dataset.theme === 'dark' ? 'light' : 'dark';
    var apply = function () {
      root.dataset.theme = next;
      paintShots();
      try { localStorage.setItem('packman-theme', next); } catch (e) {}
    };
    var r = ev.currentTarget.getBoundingClientRect();
    root.style.setProperty('--vx', (r.left + r.width / 2) + 'px');
    root.style.setProperty('--vy', (r.top + r.height / 2) + 'px');
    if (document.startViewTransition && !reduced) document.startViewTransition(apply); else apply();
  });

  // ── Scroll reveal ─────────────────────────────────────────────────────────
  $$('.reveal, [data-meter]').forEach(function (el) {
    if (!('IntersectionObserver' in window)) { el.classList.add('is-in'); return; }
    var io = new IntersectionObserver(function (entries) {
      if (entries[0].isIntersecting) { el.classList.add('is-in'); io.disconnect(); }
    }, { threshold: 0.18, rootMargin: '0px 0px -40px 0px' });
    io.observe(el);
  });

  // ── Window tilt and card spotlight ────────────────────────────────────────
  if (!reduced && matchMedia('(hover: hover)').matches) {
    $$('[data-tilt]').forEach(function (el) {
      el.addEventListener('pointermove', function (e) {
        var r = el.getBoundingClientRect();
        el.style.setProperty('--ry', (((e.clientX - r.left) / r.width - 0.5) * 3).toFixed(2) + 'deg');
        el.style.setProperty('--rx', (((e.clientY - r.top) / r.height - 0.5) * -2.4).toFixed(2) + 'deg');
      });
      el.addEventListener('pointerleave', function () { el.style.setProperty('--rx', '0deg'); el.style.setProperty('--ry', '0deg'); });
    });
    $$('.card').forEach(function (el) {
      el.addEventListener('pointermove', function (e) {
        var r = el.getBoundingClientRect();
        el.style.setProperty('--mx', (e.clientX - r.left) + 'px');
        el.style.setProperty('--my', (e.clientY - r.top) + 'px');
      });
    });
  }

  // ── Recordings ────────────────────────────────────────────────────────────
  // Played only while on screen. With reduced motion the poster stays and the controls are shown.
  $$('video[data-clip]').forEach(function (video) {
    if (reduced) { video.controls = true; return; }
    watch(video, function (v) {
      if (v) video.play().catch(function () {}); else video.pause();
    }, 0.4);
  });

  // ── Remote test illustration ──────────────────────────────────────────────
  (function () {
    var box = $('[data-remote]');
    if (!box) return;
    var log = $('[data-log]', box), status = $('[data-log-status]', box), buttons = $$('[data-mode]', box);
    var INTRO = {
      winrm: [['Connecting to TEST-PC-01 over WinRM', ''], ['Staging package over the C$ admin share', '']],
      psexec: [['Starting PsExec against TEST-PC-01', ''], ['Staging package over the C$ admin share', '']],
      sandbox: [['Starting a disposable Windows Sandbox', ''], ['Mapping the package folder read-only', '']]
    };
    var BODY = [
      ['Running as NT AUTHORITY\\SYSTEM', ''],
      ['> Invoke-AppDeployToolkit.exe Install -DeployMode Silent', 'cmd'],
      ['[Initialization] Contoso Reader 4.2.0 x64, deployment type Install', 'phase'],
      ['[Pre-Install] No running processes to close', 'phase'],
      ['[Install] Executing MSI installation: ContosoReader-4.2.0-x64.msi', 'phase'],
      ['[Install] msiexec.exe finished with exit code 0', 'phase'],
      ['[Finalization] Install completed with exit code 0', 'good'],
      ['Suggested detection rule: file version of ContosoReader.exe is at least 4.2.0', 'cmd']
    ];
    var mode = 'winrm', run = 0, active = false;
    var sleep = function (ms) { return new Promise(function (r) { setTimeout(r, ms); }); };

    function add(text, cls, n) {
      var line = document.createElement('span'); line.className = 'line';
      var t = document.createElement('span'); t.className = 't';
      var secs = 2 + n * 3 + (n > 6 ? 14 : 0);
      t.textContent = '09:41:' + String(secs).padStart(2, '0');
      var m = document.createElement('span'); if (cls) m.className = cls; m.textContent = text;
      line.appendChild(t); line.appendChild(m); log.appendChild(line);
    }
    function setStatus(text, good) { status.textContent = 'Status: ' + text; status.classList.toggle('good', !!good); }
    function finalState() {
      log.textContent = '';
      INTRO[mode].concat(BODY).forEach(function (l, n) { add(l[0], l[1], n); });
      setStatus('installed, exit code 0', true);
    }
    async function play() {
      var id = ++run;
      while (id === run) {
        log.textContent = ''; setStatus('running');
        var lines = INTRO[mode].concat(BODY);
        for (var n = 0; n < lines.length; n++) {
          await sleep(n === 7 ? 1500 : 420 + Math.random() * 420);
          if (id !== run) return;
          add(lines[n][0], lines[n][1], n);
          if (n === 8) setStatus('installed, exit code 0', true);
        }
        await sleep(5200);
      }
    }
    buttons.forEach(function (b) {
      b.addEventListener('click', function () {
        mode = b.dataset.mode;
        buttons.forEach(function (x) { x.classList.toggle('is-on', x === b); });
        if (reduced || !active) finalState(); else play();
      });
    });
    if (reduced) { finalState(); return; }
    watch(box, function (v) {
      if (v && !active) { active = true; play(); }
      else if (!v && active) { active = false; run++; }
    }, 0.4);
  })();

  // ── Count-up numbers ──────────────────────────────────────────────────────
  $$('[data-meter]').forEach(function (meter) {
    if (reduced) return;
    var cells = $$('[data-count]', meter), done = false;
    cells.forEach(function (c) { c.textContent = '0'; });
    watch(meter, function (v) {
      if (!v || done) return; done = true;
      var t0 = performance.now();
      (function tick(now) {
        var p = Math.min(1, (now - t0) / 1400), e = 1 - Math.pow(1 - p, 3);
        cells.forEach(function (c) { c.textContent = Math.round(Number(c.dataset.count) * e); });
        if (p < 1) requestAnimationFrame(tick);
      })(t0);
    }, 0.5);
  });

  // ── Copy buttons ──────────────────────────────────────────────────────────
  $$('[data-copy]').forEach(function (btn) {
    btn.addEventListener('click', function () {
      var text = document.getElementById(btn.dataset.copy).textContent;
      var ok = function () {
        btn.textContent = 'Copied'; btn.classList.add('is-done');
        setTimeout(function () { btn.textContent = 'Copy'; btn.classList.remove('is-done'); }, 1600);
      };
      if (navigator.clipboard) navigator.clipboard.writeText(text).then(ok, function () {});
    });
  });

  // ── Download button: name the newest release ──────────────────────────────
  (function () {
    var links = $$('[data-download]'), labels = $$('[data-download-label]'), notes = $$('[data-release-note]');
    var setAll = function (els, text) { els.forEach(function (el) { el.textContent = text; }); };

    if (DOWNLOAD_URL) {
      links.forEach(function (a) { a.href = DOWNLOAD_URL; });
      return;
    }
    function render(rel) {
      if (rel && rel.none) {
        setAll(labels, 'Releases on GitHub');
        links.forEach(function (a) { a.href = 'https://github.com/' + REPO + '/releases'; });
        setAll(notes, 'The first signed release has not been published yet. Until then, build Packman from source.');
        return;
      }
      if (!rel || !rel.zip) return;
      links.forEach(function (a) { a.href = rel.zip; });
      setAll(labels, 'Download ' + rel.tag + ' for Windows');
      var parts = [rel.name];
      if (rel.size) parts.push((rel.size / 1048576).toFixed(0) + ' MB');
      parts.push('signed, with a SHA-256 checksum');
      if (rel.date) parts.push('released ' + new Date(rel.date).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' }));
      setAll(notes, parts.join(' · ') + '. Needs the .NET 10 Desktop Runtime.');
      $$('[data-zip-name]').forEach(function (el) { el.textContent = rel.name; });
    }
    var cached = null;
    try { cached = JSON.parse(sessionStorage.getItem('packman-release')); } catch (e) {}
    if (cached) { render(cached); return; }

    fetch('https://api.github.com/repos/' + REPO + '/releases/latest', { headers: { Accept: 'application/vnd.github+json' } })
      .then(function (res) {
        if (res.status === 404) return { none: true };
        if (!res.ok) throw new Error('GitHub answered ' + res.status);
        return res.json().then(function (j) {
          // The installer when the release has one, else the zip.
          var named = function (ext) { return (j.assets || []).filter(function (a) { return a.name.slice(-ext.length) === ext; })[0]; };
          var zip = named('-win-x64.msi') || named('-win-x64.zip');
          return zip ? { tag: j.tag_name, name: zip.name, zip: zip.browser_download_url, size: zip.size, date: j.published_at } : null;
        });
      })
      .then(function (rel) {
        if (!rel) return;
        try { sessionStorage.setItem('packman-release', JSON.stringify(rel)); } catch (e) {}
        render(rel);
      })
      .catch(function () { /* Offline or rate limited: the plain link to the latest release still works. */ });
  })();
})();
