const NS = 'http://www.w3.org/2000/svg';

function h(tag, props, ...children) {
  const el = document.createElement(tag);
  for (const [key, value] of Object.entries(props || {})) {
    if (value === null || value === undefined || value === false) continue;
    if (key.startsWith('on')) el.addEventListener(key.slice(2), value);
    else if (key === 'class') el.className = value;
    else if (key === 'style') el.style.cssText = value;
    else if (key in el && typeof value !== 'string') el[key] = value;
    else el.setAttribute(key, value);
  }
  add(el, children);
  return el;
}

function add(el, children) {
  for (const child of children.flat(Infinity)) {
    if (child === null || child === undefined || child === false) continue;
    el.append(child instanceof Node ? child : String(child));
  }
}

function svg(tag, props, ...children) {
  const el = document.createElementNS(NS, tag);
  for (const [key, value] of Object.entries(props || {})) el.setAttribute(key, value);
  add(el, children);
  return el;
}

const ICONS = {
  overview: 'M4 13a8 8 0 1 1 16 0M12 13l4-4M4 18h16',
  issues: 'M12 4 3 19h18zM12 10v4M12 16.5v.5',
  settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 5v4M9 15v4',
  hardware: 'M7 7h10v10H7zM10 3v4M14 3v4M10 17v4M14 17v4M3 10h4M3 14h4M17 10h4M17 14h4',
  agent: 'M5 5h14v10H11l-4 4v-4H5zM9 10h.01M12 10h.01M15 10h.01',
  history: 'M4 12a8 8 0 1 0 2.5-5.8L4 8M4 4v4h4M12 8v4l3 2',
  good: 'M5 12.5 10 17l9-10',
  bad: 'm7 7 10 10M17 7 7 17',
  tool: 'M14 6a4 4 0 0 0-5 5l-6 6 3 3 6-6a4 4 0 0 0 5-5l-3 3-3-3z'
};

function icon(name, color) {
  return svg('svg', { viewBox: '0 0 24 24', 'aria-hidden': 'true', fill: 'none', stroke: color || 'currentColor', 'stroke-width': 1.8, 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }, svg('path', { d: ICONS[name] }));
}

const SEVERITY = {
  critical: { label: 'Critical', color: 'var(--critical)', shape: 'M8 3h8l5 5v8l-5 5H8l-5-5V8zM12 8v5M12 16v.5' },
  serious: { label: 'Important', color: 'var(--serious)', shape: 'M12 3 2.5 20h19zM12 10v4M12 16.5v.5' },
  warning: { label: 'Needs attention', color: 'var(--warning)', shape: 'M12 3l9 9-9 9-9-9zM12 8v5M12 15.5v.5' },
  info: { label: 'Info', color: 'var(--text-2)', shape: 'M12 3a9 9 0 1 0 0 18 9 9 0 0 0 0-18M12 11v5M12 8v.5' }
};

function severity(name) {
  const s = SEVERITY[name];
  return h('span', { class: 'sev', title: s.label }, svg('svg', { viewBox: '0 0 24 24', role: 'img', 'aria-label': s.label, fill: 'none', stroke: s.color, 'stroke-width': 2, 'stroke-linejoin': 'round', 'stroke-linecap': 'round' }, svg('path', { d: s.shape })));
}

const fmt = (value, digits = 0) => value === null || value === undefined ? '—' : Number(value).toLocaleString('en-US', { minimumFractionDigits: digits, maximumFractionDigits: digits });
const gb = mb => fmt(mb / 1024, 1);
const plural = (n, one, many) => n === 1 ? one : many;

const mounted = new WeakMap();
function mount(el, key, render) {
  const signature = typeof key === 'string' ? key : JSON.stringify(key);
  if (mounted.get(el) === signature) return false;
  mounted.set(el, signature);
  el.replaceChildren();
  add(el, [render()]);
  return true;
}

function setText(el, value) {
  if (el && el.textContent !== value) el.textContent = value;
}

const host = window.chrome && window.chrome.webview;
const waiting = new Map();
const listeners = new Map();
let nextId = 1;

function send(cmd, args) {
  const id = nextId++;
  return new Promise((resolve, reject) => {
    waiting.set(id, { resolve, reject });
    host.postMessage({ id, cmd, args: args || {} });
  });
}

function on(name, handler) { listeners.set(name, handler); }

if (host) host.addEventListener('message', e => {
  const message = e.data;
  if (message.type === 'reply') {
    const pending = waiting.get(message.id);
    waiting.delete(message.id);
    if (!pending) return;
    if (message.ok) pending.resolve(message.data); else pending.reject(new Error(message.error));
  } else if (message.type === 'event') listeners.get(message.name)?.(message.data);
});

function toast(ok, message, action) {
  const el = h('div', { class: 'toast' }, icon(ok ? 'good' : 'bad', ok ? 'var(--good)' : 'var(--critical)'), h('div', null, message, action ? h('div', null, h('button', { class: 'link', onclick: () => { el.remove(); action.run(); } }, action.label)) : null));
  document.getElementById('toasts').append(el);
  setTimeout(() => el.remove(), ok ? 6500 : 9000);
}

function openDialog(...content) {
  const dialog = document.getElementById('dialog');
  dialog.replaceChildren(h('div', { class: 'dlg' }, ...content));
  if (!dialog.open) dialog.showModal();
}

function closeDialog() { document.getElementById('dialog').close(); }

function markdown(text) {
  const inline = line => line.split(/(\*\*[^*]+\*\*|`[^`]+`)/g).filter(Boolean).map(part =>
    part.startsWith('**') && part.length > 4 ? h('strong', null, part.slice(2, -2)) : part.startsWith('`') && part.length > 2 ? h('code', null, part.slice(1, -1)) : part);
  const nodes = [];
  let list = null;
  for (const raw of text.split('\n')) {
    const line = raw.trim();
    const item = line.match(/^(?:[-*•]|(\d+)[.)])\s+(.*)$/);
    if (item) {
      const tag = item[1] ? 'ol' : 'ul';
      if (!list || list.tagName.toLowerCase() !== tag) nodes.push(list = h(tag, item[1] ? { start: item[1] } : null));
      list.append(h('li', null, inline(item[2])));
      continue;
    }
    if (!line) continue;
    list = null;
    const heading = line.match(/^#{1,4}\s+(.*)$/);
    nodes.push(heading ? h('h3', null, inline(heading[1])) : h('p', null, inline(line)));
  }
  return nodes;
}
