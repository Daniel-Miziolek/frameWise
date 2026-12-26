const chat = { items: [], busy: false, stream: null, thinking: null };

function hasAccess() { return store.settings?.hasKey || store.settings?.hasEnvironment; }

function settingsDialog() {
  const s = store.settings;
  const key = h('input', { type: 'password', placeholder: s.hasKey ? 'Key saved. Enter a new one to replace it' : 'sk-ant-…', autocomplete: 'off', spellcheck: 'false' });
  const model = h('select', null, s.models.map(m => h('option', { value: m, selected: m === s.model }, m === 'claude-opus-5-6' ? 'Claude Opus 5.6 (most accurate)' : 'Claude Sonnet 5.6 (cheaper)')));
  const auto = h('input', { type: 'checkbox', checked: s.autoApproveSafe });
  const save = async (extra = {}) => {
    const args = { model: model.value, autoApproveSafe: auto.checked, ...extra };
    if (key.value.trim()) args.key = key.value.trim();
    try {
      store.settings = await send('settings', args);
      closeDialog();
      renderAgent();
      toast(true, 'Settings saved.');
    } catch (error) { toast(false, error.message); }
  };
  openDialog(h('h2', null, 'Assistant settings'),
    h('label', null, 'Claude API key', key),
    h('p', { class: 'muted', style: 'font-size:13px' }, 'The key is encrypted with your Windows account and is only ever sent to Claude. Requests are billed at API rates. ', h('button', { class: 'link', onclick: () => send('openConsole') }, 'Create a key in Claude Console')),
    h('label', null, 'Model', model),
    h('label', { class: 'check' }, auto, h('span', null, 'Run low-risk actions that can be undone without asking. The assistant always asks before closing programs or changing game files.')),
    h('div', { class: 'row' }, s.hasKey ? h('button', { class: 'btn', onclick: () => { key.value = ''; save({ key: '' }); } }, 'Remove key') : null, h('button', { class: 'btn', onclick: closeDialog }, 'Cancel'), h('button', { class: 'btn primary', onclick: () => save() }, 'Save')));
}

function renderAgent() {
  const el = $('view-agent');
  if (!store.settings) return;
  mount(el, 'agent', () => {
    const input = h('textarea', { id: 'prompt', placeholder: 'Say what to improve, e.g. “I want a stable 144 FPS”', 'aria-label': 'Message to the assistant', onkeydown: e => { if (e.key === 'Enter' && !e.shiftKey) { e.preventDefault(); submit(); } } });
    const submit = () => { const text = input.value.trim(); if (!text || chat.busy) return; input.value = ''; askAgent(text); };
    return [
      h('div', { class: 'head' }, h('div', null, h('h1', null, 'AI assistant'), h('p', null, 'Reviews your measurements, suggests changes and makes them once you approve.')), h('div', { class: 'hero-actions', style: 'padding:0;margin:0' }, h('button', { class: 'btn', onclick: resetChat }, 'New chat'), h('button', { class: 'btn', onclick: settingsDialog }, 'Settings'))),
      h('div', { class: 'log', id: 'log', 'aria-live': 'polite' }),
      h('div', { class: 'composer' }, h('div', { class: 'chips', id: 'chips' }), h('form', { onsubmit: e => { e.preventDefault(); submit(); } }, input, h('div', { id: 'sendBox' })))
    ];
  });
  mount($('chips'), [chat.busy, store.tick?.game?.name], () => ['Find what limits my FPS', 'Apply the safe optimizations', 'Reduce stutter', 'Lower temperatures'].map(text => h('button', { disabled: chat.busy, onclick: () => askAgent(text) }, text)));
  mount($('sendBox'), [chat.busy], () => chat.busy ? h('button', { class: 'btn', type: 'button', onclick: () => send('agent.stop') }, 'Stop') : h('button', { class: 'btn primary', type: 'submit' }, 'Send'));
  if (!chat.items.length) mount($('log'), ['welcome', hasAccess()], welcome);
}

function welcome() {
  return h('div', { class: 'welcome' },
    h('h2', null, 'What the assistant can do'),
    h('ul', null, h('li', null, 'read measurements, game settings and detected issues,'), h('li', null, 'change Windows and in-game graphics settings, close background programs,'), h('li', null, 'measure FPS after a change and undo what did not help.')),
    h('p', { class: 'muted' }, 'Sent to Claude (Anthropic): your hardware list, measurements, game settings and the names of background programs. Files, paths and window titles stay on this PC.'),
    hasAccess() ? null : h('div', { class: 'notice' }, h('strong', null, 'Add a Claude API key first'), h('span', { class: 'muted' }, 'Diagnosis and regular actions work without it, but the assistant cannot reply.'), h('button', { class: 'btn primary', onclick: settingsDialog }, 'Add key')));
}

async function resetChat() {
  await send('agent.reset');
  chat.items = [];
  chat.stream = null;
  chat.thinking = null;
  mounted.delete($('log'));
  renderAgent();
}

function push(node) {
  const log = $('log');
  if (!chat.items.length) log.replaceChildren();
  mounted.delete(log);
  dropThinking();
  settle();
  chat.items.push(node);
  const near = log.scrollHeight - log.scrollTop - log.clientHeight < 120;
  log.append(node);
  if (near || node.classList.contains('user') || node.classList.contains('approve')) log.scrollTop = log.scrollHeight;
  return node;
}

function dropThinking() {
  if (!chat.thinking) return;
  chat.thinking.remove();
  chat.items = chat.items.filter(i => i !== chat.thinking);
  chat.thinking = null;
}

function settle() { $('log')?.querySelectorAll('.step.live').forEach(el => { el.classList.remove('live'); el.prepend(icon('good', 'var(--good)')); }); }

function askAgent(text) {
  renderAgent();
  if (chat.busy) return toast(false, 'The assistant is still working. Stop it or wait.');
  if (!hasAccess()) return settingsDialog();
  push(h('div', { class: 'msg user' }, text));
  chat.busy = true;
  renderAgent();
  send('agent.run', { prompt: text }).catch(error => { chat.busy = false; toast(false, error.message); renderAgent(); });
}

on('agent.text', ({ text }) => {
  if (!chat.stream) {
    chat.stream = { text: '', node: push(h('div', { class: 'msg ai' })) };
  }
  const log = $('log');
  const near = log.scrollHeight - log.scrollTop - log.clientHeight < 120;
  chat.stream.text += text;
  chat.stream.node.replaceChildren(...markdown(chat.stream.text));
  if (near) log.scrollTop = log.scrollHeight;
});
on('agent.thinking', () => { const node = push(h('div', { class: 'step live' }, 'Thinking')); chat.thinking = node; });
on('agent.break', () => { chat.stream = null; });
on('agent.note', ({ text }) => push(h('div', { class: 'step' }, icon('agent'), h('span', null, text))));
on('agent.tool', ({ label }) => push(h('div', { class: 'step live' }, h('span', null, label))));
on('agent.result', ({ ok, message }) => push(h('div', { class: 'step' }, icon(ok ? 'good' : 'bad', ok ? 'var(--good)' : 'var(--critical)'), h('span', null, message))));
on('agent.approval', ({ id, label, reason, risk, restart }) => {
  const row = h('div', { class: 'row' });
  const card = h('div', { class: 'approve' }, h('span', { class: 'muted' }, 'The assistant is asking for approval'), h('h3', null, label), h('p', null, reason), h('span', { class: 'muted', style: 'font-size:13px' }, `Risk: ${risk}${restart ? ', requires a restart' : ''}`), row);
  const answer = approved => {
    send('agent.approve', { id, approved });
    card.classList.add('done');
    row.replaceChildren(icon(approved ? 'good' : 'bad', approved ? 'var(--good)' : 'var(--text-2)'), approved ? 'Approved' : 'Declined');
    row.firstChild.style.width = '18px';
  };
  row.append(h('button', { class: 'btn primary', onclick: () => answer(true) }, 'Approve'), h('button', { class: 'btn', onclick: () => answer(false) }, 'Decline'));
  push(card);
  if (store.view !== 'agent') toast(true, `The assistant is waiting for approval: ${label}`, { label: 'Show', run: () => show('agent') });
});
on('agent.error', ({ message, kind }) => push(h('div', { class: 'notice' }, h('strong', null, message), kind === 'auth' ? h('button', { class: 'btn small', onclick: settingsDialog }, 'Open settings') : null)));
on('agent.done', async () => {
  dropThinking();
  chat.busy = false;
  chat.stream = null;
  settle();
  $('log')?.querySelectorAll('.approve:not(.done)').forEach(card => { card.classList.add('done'); card.querySelector('.row').replaceChildren('Cancelled'); });
  store.history = await send('history');
  render();
});
