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
  $$('.reveal').forEach(function (el) {
    if (!('IntersectionObserver' in window)) { el.classList.add('is-in'); return; }
    var io = new IntersectionObserver(function (entries) {
      if (entries[0].isIntersecting) { el.classList.add('is-in'); io.disconnect(); }
    }, { threshold: 0.18, rootMargin: '0px 0px -40px 0px' });
    io.observe(el);
  });

  // ── Recordings ────────────────────────────────────────────────────────────
  // Played only while on screen. With reduced motion the poster stays and the controls are shown.
  $$('video[data-clip]').forEach(function (video) {
    if (reduced) { video.controls = true; return; }
    watch(video, function (v) {
      if (v) video.play().catch(function () {}); else video.pause();
    }, 0.4);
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
        setAll(notes, 'The first release has not been published yet. Until then, build Packman from source.');
        return;
      }
      if (!rel || !rel.zip) return;
      links.forEach(function (a) { a.href = rel.zip; });
      setAll(labels, 'Download ' + rel.tag + ' for Windows');
      var parts = [rel.name];
      if (rel.size) parts.push((rel.size / 1048576).toFixed(0) + ' MB');
      parts.push('with a SHA-256 checksum');
      if (rel.date) parts.push('released ' + new Date(rel.date).toLocaleDateString(undefined, { year: 'numeric', month: 'short', day: 'numeric' }));
      setAll(notes, parts.join(' · ') + '. Needs the .NET 10 Desktop Runtime.');
      $$('[data-zip-name]').forEach(function (el) { el.textContent = rel.name; });
    }
    var cached = null;
    try { cached = JSON.parse(sessionStorage.getItem('packman-release')); } catch (e) {}
    // Show the remembered release at once, and ask GitHub again once it is ten minutes old,
    // so a tab left open across a release picks up the new version on reload.
    if (cached) {
      render(cached);
      if (cached.at && Date.now() - cached.at < 600000) return;
    }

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
        rel.at = Date.now();
        try { sessionStorage.setItem('packman-release', JSON.stringify(rel)); } catch (e) {}
        render(rel);
      })
      .catch(function () { /* Offline or rate limited: the plain link to the latest release still works. */ });
  })();
})();
