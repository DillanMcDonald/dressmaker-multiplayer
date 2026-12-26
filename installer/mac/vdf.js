// Sets or clears Dressmaker's Steam launch option in a Steam localconfig.vdf (macOS JavaScript for Automation).
//
//   osascript -l JavaScript vdf.js set   <localconfig.vdf> <appid> <launch options>
//   osascript -l JavaScript vdf.js clear <localconfig.vdf> <appid> <marker>   # clear only if it contains <marker>
//   osascript -l JavaScript vdf.js get   <localconfig.vdf> <appid>
//
// The file is rewritten only when something changes; a copy of the original is kept next to it (.bak).
// Steam must not be running, or it overwrites the file when it exits.

ObjC.import('Foundation');

function read(path) {
  const s = $.NSString.stringWithContentsOfFileEncodingError(path, $.NSUTF8StringEncoding, null);
  if (s.isNil()) throw new Error('Cannot read ' + path);
  return s.js;
}

function write(path, text) {
  const ok = $(text).writeToFileAtomicallyEncodingError(path, true, $.NSUTF8StringEncoding, null);
  if (!ok) throw new Error('Cannot write ' + path);
}

// ---- KeyValues text format: "key" "value" pairs and "key" { ... } blocks; order and duplicates kept. ----

function parse(text) {
  let i = 0;
  const n = text.length;
  function skip() {
    for (;;) {
      while (i < n && /\s/.test(text[i])) i++;
      if (text.startsWith('//', i)) { while (i < n && text[i] !== '\n') i++; continue; }
      return;
    }
  }
  function str() {
    if (text[i] !== '"') { // unquoted token
      const start = i;
      while (i < n && !/[\s{}"]/.test(text[i])) i++;
      return text.slice(start, i);
    }
    i++;
    let out = '';
    while (i < n && text[i] !== '"') {
      if (text[i] === '\\' && i + 1 < n) { const c = text[i + 1]; out += c === 'n' ? '\n' : c === 't' ? '\t' : c; i += 2; }
      else out += text[i++];
    }
    i++;
    return out;
  }
  function block(top) {
    const items = [];
    for (;;) {
      skip();
      if (i >= n) { if (top) return items; throw new Error('Unexpected end of file'); }
      if (text[i] === '}') { if (top) throw new Error('Unexpected }'); i++; return items; }
      const key = str();
      skip();
      if (text[i] === '{') { i++; items.push({ key, children: block(false) }); }
      else items.push({ key, value: str() });
    }
  }
  return block(true);
}

function esc(s) { return s.replace(/\\/g, '\\\\').replace(/"/g, '\\"'); }

function serialize(items, depth) {
  const tab = '\t'.repeat(depth);
  let out = '';
  for (const it of items) {
    if (it.children) out += `${tab}"${esc(it.key)}"\n${tab}{\n${serialize(it.children, depth + 1)}${tab}}\n`;
    else out += `${tab}"${esc(it.key)}"\t\t"${esc(it.value)}"\n`;
  }
  return out;
}

function find(items, key) { return items.find(it => it.children && it.key.toLowerCase() === key.toLowerCase()); }

function child(items, key, create) {
  let c = find(items, key);
  if (!c && create) { c = { key, children: [] }; items.push(c); }
  return c;
}

// UserLocalConfigStore > Software > Valve > Steam > apps > <appid>
function appBlock(root, appid, create) {
  let node = child(root, 'UserLocalConfigStore', create);
  for (const k of ['Software', 'Valve', 'Steam', 'apps']) { if (!node) return null; node = child(node.children, k, create); }
  return node ? child(node.children, appid, create) : null;
}

function run(argv) {
  const [mode, path, appid, arg] = argv;
  const original = read(path);
  const root = parse(original);
  const app = appBlock(root, appid, mode === 'set');
  const opt = app && app.children.find(it => !it.children && it.key.toLowerCase() === 'launchoptions');
  if (mode === 'get') return opt ? opt.value : '';

  if (mode === 'set') {
    if (opt && opt.value === arg) return 'unchanged';
    if (opt) opt.value = arg; else app.children.push({ key: 'LaunchOptions', value: arg });
  } else if (mode === 'clear') {
    if (!opt || !opt.value.includes(arg)) return 'unchanged';
    app.children.splice(app.children.indexOf(opt), 1);
  } else throw new Error('Unknown mode ' + mode);

  write(path + '.bak', original);
  write(path, serialize(root, 0));
  return 'changed';
}
