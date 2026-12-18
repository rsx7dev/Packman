/* Packman live demo: a small clickable copy of the app with sample data. Nothing leaves the page. */
(function () {
  'use strict';

  var app = document.getElementById('app');
  if (!app) return;
  var root = document.documentElement;
  var $ = function (s) { return app.querySelector(s); };
  var view = $('#view'), foot = $('#foot'), side = $('#side'), body = $('.d-body');
  var toastEl = document.getElementById('toast');

  // ── Sample data ───────────────────────────────────────────────────────────
  var SHARE = '\\\\fileserver\\IntuneApps';
  var INSTALL_CMD = 'Invoke-AppDeployToolkit.exe -DeploymentType Install -DeployMode Silent';
  var UNINSTALL_CMD = 'Invoke-AppDeployToolkit.exe -DeploymentType Uninstall -DeployMode Silent';
  var SAMPLES = [
    { id: 'reader', file: 'ContosoReader-4.2.0-x64.msi', type: 'MSI', size: '48.2 MB', vendor: 'Contoso', name: 'Contoso Reader', version: '4.2.0', proc: 'ContosoReader', code: '{7B1F4C52-9D3E-4A86-B0C7-2E5A9F81D364}' },
    { id: 'notes', file: 'FabrikamNotesSetup-2.8.1.exe', type: 'EXE', size: '112.6 MB', vendor: 'Fabrikam', name: 'Fabrikam Notes', version: '2.8.1', proc: 'Notes', args: '/S', path: 'C:\\Program Files\\Fabrikam\\Notes\\Notes.exe' },
    { id: 'vpn', file: 'NorthwindVpnClient-5.0.3.msi', type: 'MSI', size: '21.9 MB', vendor: 'Northwind', name: 'Northwind VPN Client', version: '5.0.3', proc: 'NorthwindVpn', code: '{C40E9A17-36D2-4F5B-8E11-A9D07B3C6F28}' }
  ];
  var GROUPS = ['Pilot devices', 'Finance workstations', 'Engineering laptops', 'All devices'];
  var DEVICES = ['LAB-WIN11-01', 'LAB-WIN11-02', 'LAB-WIN10-07'];
  // counts: installed, pending, failed, not applicable
  var APPS = [
    { name: 'Contoso Reader', vendor: 'Contoso', version: '4.1.0', intent: 'Required', groups: ['All devices'], counts: [104, 8, 3, 5] },
    { name: 'Fabrikam Notes', vendor: 'Fabrikam', version: '2.7.0', intent: 'Available', groups: ['Finance workstations'], counts: [37, 2, 0, 1] },
    { name: 'Northwind VPN Client', vendor: 'Northwind', version: '4.9.2', intent: 'Required', groups: ['All devices'], counts: [96, 14, 6, 4] },
    { name: 'Tailspin Designer', vendor: 'Tailspin Toys', version: '11.3.0', intent: 'Available', groups: ['Engineering laptops'], counts: [22, 5, 1, 0] },
    { name: 'Wingtip Print Agent', vendor: 'Wingtip', version: '3.1.4', intent: 'Required', groups: ['Pilot devices'], counts: [11, 1, 0, 0] },
    { name: 'Litware PDF Tools', vendor: 'Litware', version: '9.0.1', intent: 'Required', groups: ['All devices'], counts: [112, 3, 2, 3] }
  ];
  var STATES = [['Installed', 'd-ok'], ['Pending', 'd-warn'], ['Failed', 'd-bad'], ['Not applicable', 'd-idle']];

  // ── State ─────────────────────────────────────────────────────────────────
  var S = {
    page: 'create', step: 0, sample: 'reader', f: {}, cfg: {}, groups: { 'Pilot devices': true }, intent: 'Required',
    generated: false, showScript: false, tested: false, published: false, busy: null,
    remote: { device: DEVICES[0], mode: 'Install', log: '', running: false },
    query: '', app: null
  };
  var timers = [];

  function esc(v) {
    return String(v).replace(/[&<>"']/g, function (c) { return { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]; });
  }
  function sample() { return SAMPLES.filter(function (x) { return x.id === S.sample; })[0]; }
  function pick(id) {
    var s = SAMPLES.filter(function (x) { return x.id === id; })[0];
    S.sample = id;
    S.f = { vendor: s.vendor, name: s.name, version: s.version, arch: 'x64', lang: 'EN', rev: '01' };
    S.cfg = {};
    S.generated = S.tested = S.published = S.showScript = false;
    S.remote.log = '';
  }
  function pkg() {
    var f = S.f;
    return [f.vendor, f.name, f.version, f.arch, f.lang, f.rev].map(function (x) { return String(x).replace(/[^\w.\-]+/g, ''); }).join('_');
  }
  function detection() {
    var s = sample();
    return s.type === 'MSI' ? 'MSI product code ' + s.code : 'File exists: ' + s.path;
  }
  function cfg(k) {
    if (S.cfg[k] !== undefined) return S.cfg[k];
    var f = S.f;
    return {
      displayName: f.name, publisher: f.vendor,
      description: f.name + ' ' + f.version + ', packaged with PSADT v4.',
      installCmd: INSTALL_CMD, uninstallCmd: UNINSTALL_CMD, detection: detection()
    }[k];
  }
  function chosenGroups() { return GROUPS.filter(function (g) { return S.groups[g]; }); }
  function stop() { timers.forEach(clearTimeout); timers = []; S.busy = null; S.remote.running = false; }
  function toast(text) {
    toastEl.textContent = text; toastEl.classList.add('is-on');
    clearTimeout(toast.t); toast.t = setTimeout(function () { toastEl.classList.remove('is-on'); }, 2800);
  }

  // ── Small builders ────────────────────────────────────────────────────────
  function field(label, key, scope, opts) {
    opts = opts || {};
    var val = scope === 'cfg' ? cfg(key) : S.f[key];
    return '<label class="d-field"' + (opts.wide ? ' style="grid-column:1/-1"' : '') + '><span>' + label + '</span>' +
      '<input data-f="' + scope + '.' + key + '" value="' + esc(val) + '"' + (S.busy || opts.off ? ' disabled' : '') + ' spellcheck="false" autocomplete="off"></label>';
  }
  function kv(rows) {
    return '<dl class="d-kv">' + rows.map(function (r) { return '<dt>' + r[0] + '</dt><dd>' + esc(r[1]) + '</dd>'; }).join('') + '</dl>';
  }
  function steps() {
    return '<ol class="d-steps">' + ['Package', 'Configure', 'Review'].map(function (t, i) {
      return '<li class="' + (i === S.step ? 'is-on' : i < S.step ? 'is-done' : '') + '"' + (i === S.step ? ' aria-current="step"' : '') + '><i>' + (i + 1) + '</i>' + t + '</li>';
    }).join('') + '</ol>';
  }
  function busyBox() {
    var b = S.busy;
    return '<div class="d-box" role="status"><b>' + esc(b.labels[Math.min(b.i, b.labels.length - 1)]) + '</b>' +
      '<div class="d-progress" style="margin-top:10px;--p:' + Math.round((b.i + .5) / b.labels.length * 100) + '%"><i></i></div></div>';
  }
  function meter(counts, big) {
    return '<div class="d-meter' + (big ? ' d-big' : '') + '" role="img" aria-label="' + counts.map(function (c, i) { return c + ' ' + STATES[i][0].toLowerCase(); }).join(', ') + '">' +
      counts.map(function (c, i) { return '<i class="' + STATES[i][1] + '" style="--w:' + c + '"></i>'; }).join('') + '</div>';
  }
  function scriptHtml() {
    var s = sample(), q = function (v) { return '<span class="s">\'' + esc(v) + '\'</span>'; };
    var install = s.type === 'MSI'
      ? '<span class="f">Start-ADTMsiProcess</span> <span class="p">-Action</span> Install <span class="p">-FilePath</span> ' + q(s.file)
      : '<span class="f">Start-ADTProcess</span> <span class="p">-FilePath</span> ' + q(s.file) + ' <span class="p">-ArgumentList</span> ' + q(s.args);
    return [
      '<span class="c">## Pre-Install</span>',
      '<span class="f">Show-ADTInstallationWelcome</span> <span class="p">-CloseProcesses</span> ' + q(s.proc) + ' <span class="p">-CloseProcessesCountdown</span> 60',
      '<span class="f">Show-ADTInstallationProgress</span>',
      '',
      '<span class="c">## Install</span>',
      install,
      '',
      '<span class="c">## Post-Install</span>',
      '<span class="f">Write-ADTLogEntry</span> <span class="p">-Message</span> ' + q(S.f.name + ' ' + S.f.version + ' installed.')
    ].join('\n');
  }

  // ── Create ────────────────────────────────────────────────────────────────
  function viewPackage() {
    var s = sample(), h = steps();
    h += '<div><h2>Create a package</h2><p class="d-sub">Pick a sample installer. Packman reads the details out of the file; every field stays editable.</p></div>';
    h += '<div class="d-chips" role="group" aria-label="Sample installers">' + SAMPLES.map(function (x) {
      return '<button type="button" class="d-chip' + (x.id === S.sample ? ' is-on' : '') + '" data-act="pick" data-id="' + x.id + '" aria-pressed="' + (x.id === S.sample) + '"' + (S.busy ? ' disabled' : '') + '>' + esc(x.name) + '<small>' + x.type + '</small></button>';
    }).join('') + '</div>';
    h += '<div class="d-source"><span aria-hidden="true"><svg viewBox="0 0 24 24"><path d="M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8zM14 3v5h5"/></svg></span><code>' + esc(SHARE + '\\Source\\' + s.file) + '</code>' +
      '<button type="button" class="d-btn" data-act="browse">Browse</button></div>';
    h += '<div class="d-form">' + field('Vendor', 'vendor', 'f') + field('Application name', 'name', 'f') + field('Version', 'version', 'f') +
      field('Architecture', 'arch', 'f') + field('Language', 'lang', 'f') + field('Revision', 'rev', 'f') + '</div>';
    if (S.busy) h += busyBox();
    else if (S.generated) {
      h += '<div class="d-banner"><div><b>Package created.</b> Nothing has been uploaded yet.<br><code>' + esc(SHARE + '\\' + pkg()) + '</code></div>' +
        '<button type="button" class="d-btn" data-act="script" aria-expanded="' + S.showScript + '">' + (S.showScript ? 'Hide script' : 'Edit script') + '</button>' +
        '<button type="button" class="d-btn" data-act="to-remote">Remote test</button></div>';
      if (S.showScript) {
        h += '<div class="d-script"><ul aria-label="Package files">' +
          ['Invoke-AppDeployToolkit.ps1', 'Invoke-AppDeployToolkit.exe', 'Files\\' + s.file, 'Config\\config.psd1', 'Assets\\AppIcon.png', 'PSAppDeployToolkit\\'].map(function (n, i) {
            return '<li' + (i ? '' : ' class="is-on"') + '>' + esc(n) + '</li>';
          }).join('') + '</ul><pre tabindex="0" aria-label="Deploy script">' + scriptHtml() + '</pre></div>' +
          '<p class="d-hint">Read-only here. The app opens this in an editor with PSADT completions.</p>';
      }
    }
    return h;
  }
  function viewConfigure() {
    var h = steps();
    h += '<div><h2>Configure the deployment</h2><p class="d-sub">Filled in from the package and the defaults in Settings.</p></div>';
    h += '<div class="d-form">' + field('Name in Intune', 'displayName', 'cfg') + field('Publisher', 'publisher', 'cfg') +
      field('Description', 'description', 'cfg', { wide: true }) + field('Install command', 'installCmd', 'cfg', { wide: true }) +
      field('Uninstall command', 'uninstallCmd', 'cfg', { wide: true }) + field('Detection rule', 'detection', 'cfg', { wide: true }) + '</div>';
    h += '<hr class="d-rule"><h3>Assignment</h3>';
    h += '<div class="d-seg" role="group" aria-label="Intent">' + ['Required', 'Available'].map(function (m) {
      return '<button type="button" data-act="intent" data-id="' + m + '" aria-pressed="' + (S.intent === m) + '">' + m + '</button>';
    }).join('') + '</div>';
    h += '<div class="d-chips" role="group" aria-label="Groups">' + GROUPS.map(function (g) {
      return '<button type="button" class="d-chip' + (S.groups[g] ? ' is-on' : '') + '" data-act="group" data-id="' + esc(g) + '" aria-pressed="' + !!S.groups[g] + '">' + esc(g) + '</button>';
    }).join('') + '</div>';
    return h;
  }
  function viewReview() {
    var g = chosenGroups(), h = steps();
    h += '<div><h2>Review and publish</h2><p class="d-sub">This is what would be sent to the tenant.</p></div>';
    h += '<ul class="d-checks"><li>Package created<span>' + esc(pkg()) + '</span></li>' +
      '<li' + (S.tested ? '' : ' class="d-todo"') + '>' + (S.tested ? 'Tested on ' + esc(S.remote.device) : 'Not tested on a device yet') +
      (S.tested ? '<span>Exit code 0</span>' : '<span><button type="button" class="d-link" data-act="to-remote">Run a test</button></span>') + '</li>' +
      '<li>Detection rule set</li>' +
      '<li' + (g.length ? '' : ' class="d-todo"') + '>' + (g.length ? 'Assigned to ' + g.length + (g.length === 1 ? ' group' : ' groups') : 'No group assigned') + '</li></ul>';
    h += '<div class="d-box">' + kv([['Name', cfg('displayName')], ['Publisher', cfg('publisher')], ['Version', S.f.version], ['Install', cfg('installCmd')],
      ['Uninstall', cfg('uninstallCmd')], ['Detection', cfg('detection')], ['Assignment', g.length ? S.intent + ': ' + g.join(', ') : 'None']]) + '</div>';
    if (S.busy) h += busyBox();
    else if (S.published) {
      h += '<div class="d-banner"><div><b>Published to the sample tenant.</b> This is a demo, so nothing was uploaded.</div>' +
        '<button type="button" class="d-btn" data-act="open-new">Show in Applications</button></div>';
    }
    return h;
  }
  function footCreate() {
    var back = S.step ? '<button type="button" class="d-btn" data-act="back"' + (S.busy ? ' disabled' : '') + '>Back</button>' : '';
    var note = ['Step 1 of 3', 'Step 2 of 3', 'Step 3 of 3'][S.step], next;
    if (S.step === 0) {
      next = S.generated ? '<button type="button" class="d-btn d-primary" data-act="next">Continue to configure</button>'
        : '<button type="button" class="d-btn d-primary" data-act="generate"' + (S.busy ? ' disabled' : '') + '>Generate package</button>';
    } else if (S.step === 1) next = '<button type="button" class="d-btn d-primary" data-act="next">Continue to review</button>';
    else {
      next = S.published ? '<button type="button" class="d-btn d-primary" data-act="restart">Package another app</button>'
        : '<button type="button" class="d-btn d-primary" data-act="publish"' + (S.busy ? ' disabled' : '') + '>Publish to Intune</button>';
    }
    return back + '<span class="d-grow">' + note + '</span>' + next;
  }
  function sideCreate() {
    var s = sample(), g = chosenGroups(), name = cfg('displayName') || '?';
    return '<h3>Deployment preview</h3>' +
      '<div class="d-head"><span class="d-avatar" aria-hidden="true">' + esc(name.charAt(0).toUpperCase()) + '</span><div><b>' + esc(name) + '</b><small>' + esc(cfg('publisher') + ' · ' + S.f.version) + '</small></div></div>' +
      kv([['Installer', s.file], ['Type', s.type], ['Size', s.size], ['Runs as', 'System'], ['Detection', s.type === 'MSI' ? 'Product code' : 'File exists'],
        ['Assigned to', g.length ? g.join(', ') : 'None']]) +
      '<hr class="d-rule"><ul class="d-checks">' +
      [['Package created', S.generated], ['Tested on a device', S.tested], ['Published', S.published]].map(function (c) {
        return '<li' + (c[1] ? '' : ' class="d-todo"') + '>' + c[0] + '</li>';
      }).join('') + '</ul>';
  }

  // ── Remote test ───────────────────────────────────────────────────────────
  function viewRemote() {
    var r = S.remote, off = r.running ? ' disabled' : '';
    var h = '<div><h2>Remote test</h2><p class="d-sub">Runs the package on a test device with the command line Intune uses. Here the device and its log are simulated.</p></div>';
    h += '<div class="d-form"><label class="d-field"><span>Package</span><input value="' + esc(pkg()) + '" disabled></label>' +
      '<label class="d-field"><span>Device</span><select data-f="remote.device"' + off + '>' + DEVICES.map(function (d) {
        return '<option' + (d === r.device ? ' selected' : '') + '>' + d + '</option>';
      }).join('') + '</select></label></div>';
    h += '<div style="display:flex;flex-wrap:wrap;gap:12px;align-items:center"><div class="d-seg" role="group" aria-label="Action">' + ['Install', 'Uninstall'].map(function (m) {
      return '<button type="button" data-act="mode" data-id="' + m + '" aria-pressed="' + (r.mode === m) + '"' + off + '>' + m + '</button>';
    }).join('') + '</div><button type="button" class="d-btn d-primary" data-act="run"' + off + '>' + (r.running ? 'Running' : 'Run test') + '</button>' +
      (S.generated ? '' : '<span class="d-hint">The package has not been generated yet; the demo runs it anyway.</span>') + '</div>';
    h += '<pre class="d-log d-tall" id="log" tabindex="0" aria-label="Test log" aria-live="polite">' + r.log + '</pre>';
    return h;
  }
  function runTest() {
    var r = S.remote, s = sample(), install = r.mode === 'Install', verb = install ? 'Install' : 'Uninstall';
    var lines = [
      ['Connecting to ' + r.device, ''],
      ['Staging ' + pkg() + ' on the device', ''],
      ['Running as NT AUTHORITY\\SYSTEM', ''],
      ['> ' + (install ? cfg('installCmd') : cfg('uninstallCmd')), 'cmd'],
      ['[Initialization] ' + S.f.name + ' ' + S.f.version + ' ' + S.f.arch + ', deployment type ' + verb, 'phase'],
      ['[Pre-' + verb + '] No running processes to close', 'phase'],
      ['[' + verb + '] ' + (s.type === 'MSI' ? 'Executing MSI ' + verb.toLowerCase() + ': ' : 'Starting ') + s.file, 'phase'],
      ['[' + verb + '] ' + (s.type === 'MSI' ? 'msiexec.exe' : s.file) + ' finished with exit code 0', 'phase'],
      ['[Finalization] ' + verb + ' completed with exit code 0', 'good'],
      [install ? 'Detection rule matched: ' + cfg('detection') : 'Detection rule no longer matches: the app is gone', 'good']
    ];
    stop(); r.running = true; r.log = ''; render();
    lines.forEach(function (l, n) {
      timers.push(setTimeout(function () {
        var secs = 7 + n * 3 + (n > 6 ? 19 : 0);
        r.log += '<span class="t">10:42:' + String(secs).padStart(2, '0') + '</span><span' + (l[1] ? ' class="' + l[1] + '"' : '') + '>' + esc(l[0]) + '</span>\n';
        var log = $('#log');
        if (log) { log.innerHTML = r.log; log.scrollTop = log.scrollHeight; }
        if (n === lines.length - 1) { r.running = false; if (install) S.tested = true; render(); toast(verb + ' test passed on ' + r.device + ' (simulated).'); }
      }, 480 * (n + 1) + (n > 6 ? 900 : 0)));
    });
  }

  // ── Applications ──────────────────────────────────────────────────────────
  function viewApps() {
    if (S.app) return viewApp(S.app);
    var q = S.query.toLowerCase();
    var list = APPS.filter(function (a) { return (a.name + ' ' + a.vendor).toLowerCase().indexOf(q) >= 0; });
    var h = '<div><h2>Applications</h2><p class="d-sub">Win32 apps in the sample tenant. Open one to see how it is landing.</p></div>';
    h += '<input class="d-search" type="search" data-f="query" value="' + esc(S.query) + '" placeholder="Search apps" aria-label="Search apps">';
    h += '<table class="d-table"><thead><tr><th>App</th><th>Version</th><th>Assignment</th><th>Install status</th></tr></thead><tbody id="rows">' + rows(list) + '</tbody></table>';
    return h;
  }
  function rows(list) {
    if (!list.length) return '<tr><td colspan="4" class="d-hint">No app matches that search.</td></tr>';
    return list.map(function (a) {
      return '<tr><td><button type="button" class="d-link" data-act="open" data-id="' + APPS.indexOf(a) + '">' + esc(a.name) + '</button><small>' + esc(a.vendor) + '</small></td>' +
        '<td>' + esc(a.version) + '</td><td>' + a.intent + '<small>' + esc(a.groups.join(', ') || 'None') + '</small></td><td>' + meter(a.counts) + '</td></tr>';
    }).join('');
  }
  function viewApp(a) {
    var total = a.counts.reduce(function (x, y) { return x + y; }, 0), list = [], n = 0;
    // Eight sample devices, spread over the states in proportion to the counts.
    a.counts.forEach(function (c, i) {
      var share = total ? Math.round(c / total * 8) : 0;
      if (c && !share) share = 1;
      for (var k = 0; k < share && list.length < 8; k++) list.push(i);
    });
    var h = '<button type="button" class="d-link" data-act="apps-back">‹ All applications</button>';
    h += '<div class="d-head"><span class="d-avatar" aria-hidden="true">' + esc(a.name.charAt(0)) + '</span><div><b>' + esc(a.name) + '</b><small>' + esc(a.vendor + ' · ' + a.version + ' · ' + a.intent) + '</small></div></div>';
    h += '<dl class="d-counts">' + a.counts.map(function (c, i) { return '<div><dt><i class="' + STATES[i][1] + '"></i>' + STATES[i][0] + '</dt><dd>' + c + '</dd></div>'; }).join('') + '</dl>';
    h += meter(a.counts, true);
    h += '<div class="d-box">' + kv([['Assigned to', a.groups.join(', ') || 'None'], ['Install', INSTALL_CMD], ['Uninstall', UNINSTALL_CMD], ['Devices', String(total)]]) + '</div>';
    h += '<table class="d-table"><thead><tr><th>Device</th><th>Status</th><th>Last check-in</th></tr></thead><tbody>' + list.map(function (st) {
      n++;
      return '<tr><td>CON-LT-0' + (117 + n * 13) + '</td><td><span class="d-state"><i class="' + STATES[st][1] + '"></i>' + STATES[st][0] + '</span></td><td>' + (n * 7 % 23 + 1) + ' h ago</td></tr>';
    }).join('') + '</tbody></table>';
    return h;
  }

  // ── Settings ──────────────────────────────────────────────────────────────
  function viewSettings() {
    var dark = root.dataset.theme !== 'light';
    var ro = function (label, val) { return '<label class="d-field" style="grid-column:1/-1"><span>' + label + '</span><input value="' + esc(val) + '" disabled></label>'; };
    return '<div><h2>Settings</h2><p class="d-sub">Set once, used by every package. Fixed in the demo.</p></div>' +
      '<div class="d-field"><span>Theme</span><div class="d-seg" role="group" aria-label="Theme">' +
      '<button type="button" data-act="theme" data-id="dark" aria-pressed="' + dark + '">Dark</button>' +
      '<button type="button" data-act="theme" data-id="light" aria-pressed="' + !dark + '">Light</button></div></div>' +
      '<div class="d-form">' + ro('Package folder', SHARE) + ro('Install command', INSTALL_CMD) + ro('Uninstall command', UNINSTALL_CMD) +
      ro('Sign-in', 'Contoso (sample tenant), read and publish') + '</div>';
  }

  // ── Render ────────────────────────────────────────────────────────────────
  function render(moved) {
    var create = S.page === 'create';
    Array.prototype.forEach.call(app.querySelectorAll('.d-nav button'), function (b) {
      if (b.dataset.page === S.page) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
    });
    body.classList.toggle('d-wide', !create);
    view.innerHTML = create ? [viewPackage, viewConfigure, viewReview][S.step]()
      : S.page === 'remote' ? viewRemote() : S.page === 'apps' ? viewApps() : viewSettings();
    foot.innerHTML = create ? footCreate() : '';
    side.innerHTML = create ? sideCreate() : '';
    if (moved) { view.scrollTop = 0; if (moved === 'focus') view.focus({ preventScroll: true }); }
    var log = $('#log'); if (log) log.scrollTop = log.scrollHeight;
  }
  function go(page) { stop(); S.page = page; S.app = null; render('focus'); }
  function progress(labels, done) {
    stop(); S.busy = { labels: labels, i: 0 }; render();
    labels.forEach(function (_, i) {
      timers.push(setTimeout(function () {
        if (i + 1 === labels.length) { S.busy = null; done(); } else S.busy.i = i + 1;
        render();
      }, 620 * (i + 1)));
    });
  }

  // ── Events ────────────────────────────────────────────────────────────────
  var ACTIONS = {
    pick: function (id) { pick(id); render(); },
    browse: function () { toast('The demo cannot read files. Pick one of the sample installers above.'); },
    generate: function () {
      progress(['Reading ' + sample().file, 'Copying the PSADT v4 template', 'Writing Invoke-AppDeployToolkit.ps1', 'Copying the installer to Files'], function () { S.generated = true; });
    },
    script: function () { S.showScript = !S.showScript; render(); },
    'to-remote': function () { go('remote'); },
    next: function () { S.step++; render('focus'); },
    back: function () { S.step--; render('focus'); },
    intent: function (id) { S.intent = id; render(); },
    group: function (id) { S.groups[id] = !S.groups[id]; render(); },
    publish: function () {
      progress(['Building the .intunewin file', 'Creating the app in the sample tenant', 'Uploading the content', 'Assigning groups'], function () {
        S.published = true;
        APPS.unshift({ name: cfg('displayName'), vendor: cfg('publisher'), version: S.f.version, intent: S.intent, groups: chosenGroups(), counts: [0, chosenGroups().length ? 24 : 0, 0, 0] });
      });
    },
    'open-new': function () { go('apps'); S.app = APPS[0]; render('focus'); },
    restart: function () { pick(S.sample === 'reader' ? 'notes' : S.sample === 'notes' ? 'vpn' : 'reader'); S.step = 0; render('focus'); },
    mode: function (id) { S.remote.mode = id; render(); },
    run: runTest,
    open: function (id) { S.app = APPS[Number(id)]; render('focus'); },
    'apps-back': function () { S.app = null; render('focus'); },
    theme: function (id) {
      if (root.dataset.theme !== id) document.getElementById('theme-toggle').click();
      setTimeout(render, 0);
    }
  };
  app.addEventListener('click', function (e) {
    var nav = e.target.closest('[data-page]');
    if (nav) { go(nav.dataset.page); return; }
    var btn = e.target.closest('[data-act]');
    if (btn && !btn.disabled) ACTIONS[btn.dataset.act](btn.dataset.id);
  });
  app.addEventListener('input', function (e) {
    var key = e.target.dataset.f;
    if (!key) return;
    if (key === 'query') { S.query = e.target.value; $('#rows').innerHTML = rows(APPS.filter(function (a) { return (a.name + ' ' + a.vendor).toLowerCase().indexOf(S.query.toLowerCase()) >= 0; })); return; }
    if (key === 'remote.device') { S.remote.device = e.target.value; return; }
    var p = key.split('.');
    S[p[0]][p[1]] = e.target.value;
    side.innerHTML = sideCreate();
  });
  // Editing the package details after generating means the package on the share is out of date.
  app.addEventListener('change', function (e) {
    var key = e.target.dataset.f || '';
    if (key.indexOf('f.') === 0 && S.generated) {
      S.generated = S.tested = S.published = S.showScript = false; S.remote.log = '';
      render(); toast('Details changed. Generate the package again.');
    }
  });

  pick('reader');
  render();
})();
