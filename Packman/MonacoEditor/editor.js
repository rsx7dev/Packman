// Hosted by StepEdit via WebView2. One model per open file, so switching tabs
// keeps unsaved edits, undo history and scroll position.
//
// Messages from C#:
//   { type: 'init', background, dark }
//   { type: 'open', path, content, language, readOnly, eol, activate }
//   { type: 'activate', path } | { type: 'close', path }
//   { type: 'markSaved', path, versionId } | { type: 'reveal', line }
//   { type: 'theme', background, dark } | { type: 'markers', path, markers: [...] }
//   { type: 'psadtVersion', version, functions, extensions } (ModuleVersion and FunctionsToExport of the package's PSAppDeployToolkit, or null; function names from its Extensions module)
//   { type: 'pickFunction' } (opens the PSADT Functions picker)
// Messages to C#:
//   { type: 'ready' } | { type: 'dirty', path, dirty } | { type: 'save' }
//   { type: 'cursor', line, column, selected }
//   { type: 'validate', path, content }
// C# reads buffers through packmanContent(path) / packmanDirty(), and applies
// watcher reloads conditionally through packmanReload(message).
let editor = null;
let activePath = null;
const files = new Map(); // path -> { model, savedVersionId, viewState, dirty }
const validateTimers = new Map(); // path -> pending debounce timer

const post = msg => window.chrome.webview.postMessage(msg);

// The function catalog is a static file next to this page; loaded once, never refetched.
PsadtIntellisense.load('psadt-functions.json');

require.config({ paths: { vs: 'vs' } });
require(['vs/editor/editor.main'], function () {
  editor = monaco.editor.create(document.getElementById('editor'), {
    value: '',
    language: 'powershell',
    theme: 'packman-code',
    fontSize: 13,
    fontFamily: "'Cascadia Code', Consolas, 'Courier New', monospace",
    minimap: { enabled: false },
    scrollBeyondLastLine: false,
    automaticLayout: true,
    renderWhitespace: 'none',
    tabSize: 4
  });
  applyTheme('#0C1322');

  const keyS = monaco.KeyCode.KeyS !== undefined ? monaco.KeyCode.KeyS : 49;
  editor.addCommand(monaco.KeyMod.CtrlCmd | keyS, () => post({ type: 'save' }));

  const keyB = monaco.KeyCode.KeyB !== undefined ? monaco.KeyCode.KeyB : 32;
  editor.addCommand(monaco.KeyMod.CtrlCmd | keyB, () => post({ type: 'toggleNav' }));

  editor.onDidChangeCursorPosition(reportCursor);
  editor.onDidChangeCursorSelection(reportCursor);

  PsadtIntellisense.register(editor);
  post({ type: 'ready' });
});

function applyTheme(background, dark) {
  monaco.editor.defineTheme('packman-code', {
    base: dark === false ? 'vs' : 'vs-dark',
    inherit: true,
    rules: [],
    colors: { 'editor.background': background }
  });
  monaco.editor.setTheme('packman-code');
  document.body.style.background = background;
}

function reportCursor() {
  const pos = editor.getPosition();
  const sel = editor.getSelection();
  if (!pos) return;
  const model = editor.getModel();
  const selected = model && sel ? model.getValueInRange(sel).length : 0;
  post({ type: 'cursor', line: pos.lineNumber, column: pos.column, selected });
}

function refreshDirty(path) {
  const f = files.get(path);
  if (!f) return;
  const dirty = f.model.getAlternativeVersionId() !== f.savedVersionId;
  if (dirty !== f.dirty) { f.dirty = dirty; post({ type: 'dirty', path, dirty }); }
}

/// The PowerShell parser runs in C#; the debounce lives here so typing stays cheap.
function scheduleValidate(path, delay) {
  clearTimeout(validateTimers.get(path));
  validateTimers.set(path, setTimeout(() => {
    validateTimers.delete(path);
    const f = files.get(path);
    if (f && f.model.getLanguageId() === 'powershell')
      post({ type: 'validate', path, content: f.model.getValue() });
  }, delay));
}

function openFile(msg) {
  let f = files.get(msg.path);
  if (f) {
    // Reload of a file we already hold: replace the text in place.
    f.model.setValue(msg.content);
  } else {
    const model = monaco.editor.createModel(msg.content, msg.language, monaco.Uri.file(msg.path));
    f = { model, savedVersionId: 0, viewState: null, dirty: false };
    files.set(msg.path, f);
    model.onDidChangeContent(() => { refreshDirty(msg.path); scheduleValidate(msg.path, 500); });
  }
  monaco.editor.setModelLanguage(f.model, msg.language || 'plaintext');
  f.model.setEOL(msg.eol === 'lf'
    ? monaco.editor.EndOfLineSequence.LF
    : monaco.editor.EndOfLineSequence.CRLF);
  f.savedVersionId = f.model.getAlternativeVersionId();
  f.dirty = false;
  f.readOnly = !!msg.readOnly;
  post({ type: 'dirty', path: msg.path, dirty: false });
  scheduleValidate(msg.path, 0);
  if (msg.activate !== false) activate(msg.path);
}

function activate(path) {
  const f = files.get(path);
  if (!f) return;
  if (activePath && files.has(activePath) && activePath !== path)
    files.get(activePath).viewState = editor.saveViewState();
  activePath = path;
  editor.setModel(f.model);
  editor.updateOptions({ readOnly: f.readOnly });
  if (f.viewState) editor.restoreViewState(f.viewState);
  editor.focus();
  reportCursor();
}

// Called from C# via ExecuteScriptAsync.
window.packmanContent = path => {
  const f = files.get(path);
  return f ? {
    content: f.model.getValue(),
    versionId: f.model.getAlternativeVersionId(),
    isDirty: f.model.getAlternativeVersionId() !== f.savedVersionId
  } : null;
};
window.packmanReload = msg => {
  const f = files.get(msg.path);
  if (!f || f.model.getAlternativeVersionId() !== msg.expectedVersionId ||
      f.model.getAlternativeVersionId() !== f.savedVersionId) return false;
  openFile(msg);
  return true;
};
window.packmanDirty = () => [...files.entries()].filter(([, f]) => f.dirty).map(([p]) => p);

window.chrome.webview.addEventListener('message', e => {
  const msg = e.data;
  if (!editor) return;
  switch (msg.type) {
    case 'init':
      if (msg.background) applyTheme(msg.background, msg.dark);
      break;
    case 'theme':
      applyTheme(msg.background, msg.dark);
      break;
    case 'psadtVersion':
      PsadtIntellisense.setVersion(msg.version, msg.functions, msg.extensions);
      break;
    case 'pickFunction':
      PsadtIntellisense.openPicker();
      break;
    case 'markers': {
      const f = files.get(msg.path);
      if (!f) break;
      monaco.editor.setModelMarkers(f.model, 'psadt', (msg.markers || []).map(m => ({
        severity: monaco.MarkerSeverity.Error,
        message: m.message,
        startLineNumber: m.line,
        startColumn: m.column,
        endLineNumber: m.endLine,
        endColumn: m.endColumn
      })));
      break;
    }
    case 'open':
      openFile(msg);
      break;
    case 'activate':
      activate(msg.path);
      break;
    case 'close': {
      const f = files.get(msg.path);
      clearTimeout(validateTimers.get(msg.path));
      validateTimers.delete(msg.path);
      if (f) { f.model.dispose(); files.delete(msg.path); }
      if (activePath === msg.path) activePath = null;
      break;
    }
    case 'markSaved': {
      const f = files.get(msg.path);
      if (f) {
        f.savedVersionId = msg.versionId;
        refreshDirty(msg.path);
      }
      break;
    }
    case 'reveal':
      editor.revealLineInCenter(msg.line);
      editor.setPosition({ lineNumber: msg.line, column: 1 });
      editor.focus();
      break;
  }
});
