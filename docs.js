/* Packman documentation page: theme switch, section filter and the current-section marker. */
(function () {
  'use strict';
  var root = document.documentElement;
  var links = Array.prototype.slice.call(document.querySelectorAll('.doc-toc a'));

  document.getElementById('theme-toggle').addEventListener('click', function () {
    var next = root.dataset.theme === 'dark' ? 'light' : 'dark';
    root.dataset.theme = next;
    try { localStorage.setItem('packman-theme', next); } catch (e) {}
  });

  // On a phone the contents start folded, and close again once a section is chosen.
  var toc = document.querySelector('.doc-toc');
  var narrow = matchMedia('(max-width: 900px)');
  if (narrow.matches) toc.open = false;
  links.forEach(function (a) {
    a.addEventListener('click', function () { if (narrow.matches) toc.open = false; });
  });

  // Filter: a chapter stays while it or one of its sections matches.
  document.getElementById('doc-filter').addEventListener('input', function (ev) {
    var q = ev.target.value.trim().toLowerCase();
    Array.prototype.forEach.call(toc.querySelectorAll(':scope > ul > li'), function (chapter) {
      var own = chapter.firstElementChild.textContent.toLowerCase().indexOf(q) >= 0;
      var any = own;
      Array.prototype.forEach.call(chapter.querySelectorAll('li'), function (li) {
        var hit = own || li.textContent.toLowerCase().indexOf(q) >= 0;
        li.hidden = !hit;
        any = any || hit;
      });
      chapter.hidden = !any;
    });
  });

  // Mark the section being read: the last heading above the top third of the window.
  var heads = links.map(function (a) { return document.getElementById(a.getAttribute('href').slice(1)); });
  var ticking = false;
  function mark() {
    ticking = false;
    var at = 0;
    for (var i = 0; i < heads.length; i++) {
      if (heads[i].getBoundingClientRect().top < window.innerHeight / 3) at = i; else break;
    }
    links.forEach(function (a, i) { a.classList.toggle('here', i === at); });
    if (!narrow.matches) links[at].scrollIntoView({ block: 'nearest' });
  }
  addEventListener('scroll', function () {
    if (!ticking) { ticking = true; requestAnimationFrame(mark); }
  }, { passive: true });
  mark();
})();
