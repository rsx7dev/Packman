// Hosted by StepEdit via WebView2. One model per open file, so switching tabs
// keeps unsaved edits, undo history and scroll position.
//
// Messages from C#:
//   { type: 'init', background, dark }
//   { type: 'open', path, content, language, readOnly, eol, activate }
//   { type: 'activate', path } | { type: 'close', path }
//   { type: 'markSaved', path, versionId } | { type: 'reveal', line }
//   { type: 'theme', background, dark }
//   { type: 'markers', path, markers: [{ line, column, endLine, endColumn, message, severity, fix }] }
//   { type: 'clipboard', action } (copy | cut | paste, when the host saw the keys first)
//   { type: 'paste', text } (answer to clipboardRead)
//   { type: 'psadtVersion', version, functions, extensions } (ModuleVersion and FunctionsToExport of the package's PSAppDeployToolkit, or null; function names from its Extensions module)
//   { type: 'pickFunction' } (opens the PSADT Functions picker)
// Messages to C#:
//   { type: 'ready' } | { type: 'dirty', path, dirty } | { type: 'save' }
//   { type: 'command', name } (saveAll | closeFile | nextFile | previousFile | findInFiles)
//   { type: 'clipboardWrite', text } | { type: 'clipboardRead' }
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
    tabSize: 4,
    bracketPairColorization: { enabled: true },
    guides: { bracketPairs: 'active', indentation: true },
    stickyScroll: { enabled: true },
    mouseWheelZoom: true,
    tabCompletion: 'on',
    suggestSelection: 'first',
    quickSuggestions: { other: true, comments: false, strings: false },
    // Monaco's own Cut, Copy and Paste entries go through execCommand, patched below.
    contextmenu: true
  });
  applyTheme('#0C1322');

  const keyS = monaco.KeyCode.KeyS !== undefined ? monaco.KeyCode.KeyS : 49;
  editor.addCommand(monaco.KeyMod.CtrlCmd | keyS, () => post({ type: 'save' }));

  const keyB = monaco.KeyCode.KeyB !== undefined ? monaco.KeyCode.KeyB : 32;
  editor.addCommand(monaco.KeyMod.CtrlCmd | keyB, () => post({ type: 'toggleNav' }));

  addShortcuts();
  monaco.languages.registerCodeActionProvider('powershell', { provideCodeActions: quickFixes });

  editor.onDidChangeCursorPosition(reportCursor);
  editor.onDidChangeCursorSelection(reportCursor);

  PsadtIntellisense.register(editor);
  post({ type: 'ready' });
});

// The shortcuts an IDE user expects that Monaco does not bind itself. Undo, find, replace,
// go to line, comment, multi-cursor, move line and the rest are Monaco's defaults.
function addShortcuts() {
  const { KeyMod: M, KeyCode: K } = monaco;
  const host = name => () => post({ type: 'command', name });
  const run = id => () => editor.trigger('packman', id, null);

  editor.addCommand(M.CtrlCmd | M.Shift | K.KeyS, host('saveAll'));
  editor.addCommand(M.CtrlCmd | K.KeyW, host('closeFile'));
  editor.addCommand(M.CtrlCmd | K.F4, host('closeFile'));
  editor.addCommand(M.CtrlCmd | K.Tab, host('nextFile'));
  editor.addCommand(M.CtrlCmd | K.PageDown, host('nextFile'));
  editor.addCommand(M.CtrlCmd | M.Shift | K.Tab, host('previousFile'));
  editor.addCommand(M.CtrlCmd | K.PageUp, host('previousFile'));
  editor.addCommand(M.CtrlCmd | K.KeyP, host('findInFiles'));
  editor.addCommand(M.CtrlCmd | M.Shift | K.KeyF, host('findInFiles'));
  editor.addCommand(M.CtrlCmd | M.Shift | K.KeyP, run('editor.action.quickCommand'));
  editor.addCommand(M.CtrlCmd | K.KeyR, run('editor.action.quickOutline'));
  editor.addCommand(M.CtrlCmd | K.F12, run('editor.action.revealDefinition'));
  editor.addCommand(M.chord(M.CtrlCmd | K.KeyK, M.CtrlCmd | K.KeyD), run('editor.action.formatDocument'));
  editor.addCommand(M.CtrlCmd | M.Shift | K.KeyD, run('editor.action.copyLinesDownAction'));
  editor.addCommand(M.Alt | K.KeyZ, () => editor.updateOptions({
    wordWrap: editor.getOption(monaco.editor.EditorOption.wordWrap) === 'off' ? 'on' : 'off'
  }));
}

// ── Clipboard ─────────────────────────────────────────────────────────
// Copy, cut and paste use the host's Windows clipboard. The browser's own can be blocked
// by policy, and the host sees Ctrl+C, Ctrl+X and Ctrl+V before this page does.

let lineCopy = null;   // what an empty selection last copied, pasted back as whole lines
let lastClipboard = { action: '', source: '', time: 0 };

function clipboardKey(e) {
  if (e.altKey || e.metaKey) return null;
  const key = e.key.toLowerCase();
  if (e.ctrlKey && !e.shiftKey) return { c: 'copy', insert: 'copy', x: 'cut', v: 'paste' }[key] || null;
  if (e.shiftKey && !e.ctrlKey) return { insert: 'paste', delete: 'cut' }[key] || null;
  return null;
}

// Ctrl+K opens a chord in the editor, and the next key belongs to it: Ctrl+K Ctrl+C comments.
// Monaco gives a chord five seconds.
let chordAt = 0;

function inChord(e) {
  if (e.key === 'Control' || e.key === 'Shift') return false;
  const pending = Date.now() - chordAt < 5000;
  const opens = !pending && e.ctrlKey && !e.shiftKey && !e.altKey && e.key.toLowerCase() === 'k' && editor && editor.hasTextFocus();
  chordAt = opens ? Date.now() : 0;
  return pending;
}

document.addEventListener('keydown', e => {
  const chord = inChord(e);
  const action = clipboardKey(e);
  if (!action || chord) return;
  e.preventDefault();
  e.stopPropagation();
  clipboard(action, 'key');
}, true);

const nativeExecCommand = document.execCommand.bind(document);
document.execCommand = (command, ...rest) => {
  const action = String(command).toLowerCase();
  if (action !== 'copy' && action !== 'cut' && action !== 'paste') return nativeExecCommand(command, ...rest);
  clipboard(action, 'menu');
  return true;
};

/// `source` is 'key', 'menu' or 'host'. The same press reported by both the page and the host runs once.
function clipboard(action, source) {
  const now = Date.now();
  const repeat = lastClipboard.action === action && lastClipboard.source !== source && now - lastClipboard.time < 150;
  lastClipboard = { action, source, time: now };
  if (repeat) return;

  if (action === 'paste') { post({ type: 'clipboardRead' }); return; }
  const text = takeSelection(action === 'cut');
  if (text) post({ type: 'clipboardWrite', text });
}

const isTextField = el => el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA');

/// The selected text of whatever has focus; a cut also removes it.
function takeSelection(cut) {
  const field = document.activeElement;
  if (editor && editor.hasTextFocus()) return takeEditorSelection(cut);
  if (isTextField(field)) {
    const text = field.value.slice(field.selectionStart, field.selectionEnd);
    if (cut && text && !field.readOnly) replaceInField(field, '');
    return text;
  }
  return String(window.getSelection());
}

function takeEditorSelection(cut) {
  const model = editor.getModel();
  const selections = (editor.getSelections() || []).slice().sort(monaco.Range.compareRangesUsingStarts);
  if (!model || !selections.length) return '';
  const crlf = monaco.editor.EndOfLinePreference.CRLF;
  const writable = cut && !editor.getOption(monaco.editor.EditorOption.readOnly);

  // Nothing selected: the whole line, as in VS Code.
  if (selections.every(s => s.isEmpty())) {
    const lines = [...new Set(selections.map(s => s.startLineNumber))];
    lineCopy = lines.map(n => model.getLineContent(n) + '\r\n').join('');
    if (writable) editor.trigger('clipboard', 'editor.action.deleteLines', null);
    return lineCopy;
  }

  lineCopy = null;
  const text = selections.map(s => model.getValueInRange(s, crlf)).join('\r\n');
  if (writable) {
    editor.pushUndoStop();
    editor.executeEdits('clipboard', selections.map(range => ({ range, text: '' })));
    editor.pushUndoStop();
  }
  return text;
}

function replaceInField(field, text) {
  field.setRangeText(text, field.selectionStart, field.selectionEnd, 'end');
  field.dispatchEvent(new Event('input', { bubbles: true }));
}

function pasteText(text) {
  if (!text) return;
  const field = document.activeElement;
  if (editor && editor.hasTextFocus()) {
    const sameLines = lineCopy !== null && text.replace(/\r/g, '') === lineCopy.replace(/\r/g, '');
    editor.trigger('keyboard', 'paste', { text, pasteOnNewLine: sameLines });
  } else if (isTextField(field) && !field.readOnly) {
    replaceInField(field, field.tagName === 'INPUT' ? text.replace(/\r?\n/g, ' ') : text);
  }
}

// ── Quick fixes ───────────────────────────────────────────────────────

const fixes = new Map(); // path -> the markers that came with a fix

function quickFixes(model, range, context) {
  const known = fixes.get(pathOf(model)) || [];
  const actions = [];
  for (const marker of context.markers) {
    const hit = known.find(m => m.line === marker.startLineNumber && m.column === marker.startColumn && m.message === marker.message);
    if (!hit) continue;
    actions.push({
      title: hit.fix.title,
      kind: 'quickfix',
      diagnostics: [marker],
      isPreferred: true,
      edit: { edits: [{ resource: model.uri, versionId: undefined, textEdit: { range: marker, text: hit.fix.text } }] }
    });
  }
  return { actions, dispose() {} };
}

function pathOf(model) {
  for (const [path, f] of files) if (f.model === model) return path;
  return null;
}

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
    case 'clipboard':
      clipboard(msg.action, 'host');
      break;
    case 'paste':
      pasteText(msg.text);
      break;
    case 'markers': {
      const f = files.get(msg.path);
      if (!f) break;
      fixes.set(msg.path, (msg.markers || []).filter(m => m.fix));
      monaco.editor.setModelMarkers(f.model, 'psadt', (msg.markers || []).map(m => ({
        severity: m.severity === 'warning' ? monaco.MarkerSeverity.Warning
          : m.severity === 'info' ? monaco.MarkerSeverity.Info : monaco.MarkerSeverity.Error,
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
      fixes.delete(msg.path);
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
