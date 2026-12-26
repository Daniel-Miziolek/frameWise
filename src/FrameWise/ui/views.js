const store = { ready: false, tick: null, specs: null, library: [], history: [], settings: null, elevated: false, view: 'overview', trend: { cpu: [], gpu: [], vram: [], ram: [] }, selected: null };
const $ = id => document.getElementById(id);

const STATES = {
  idle: ['info', 'Ready'], preview: ['info', 'Estimate'], nofps: ['warning', 'FPS not measured'], background: ['info', 'Measurement paused'], measuring: ['info', 'Measuring'],
  below: ['serious', 'Below expected'], ok: ['good', 'As expected'], above: ['good', 'Above estimate']
};

async function applyAction(action, button) {
  if (button) button.disabled = true;
  try {
    const result = await send('apply', { id: action.id, args: action.args });
    store.history = result.history;
    renderHistory();
    const last = result.history[0];
    toast(result.ok, result.message, result.ok && last?.reversible ? { label: 'Undo', run: () => revert(last.id) } : null);
  } catch (error) { toast(false, error.message); }
  if (button) button.disabled = false;
}

async function revert(id) {
  try {
    const result = await send('revert', { id });
    store.history = result.history;
    renderHistory();
    toast(result.ok, result.message);
  } catch (error) { toast(false, error.message); }
}

async function applySafe(button) {
  const actions = safeActions();
  button.disabled = true;
  let done = 0;
  const failed = [];
  for (const action of actions) {
    try {
      const result = await send('apply', { id: action.id, args: action.args });
      store.history = result.history;
      if (result.ok) done++; else failed.push(`${action.label}: ${result.message}`);
    } catch (error) { failed.push(`${action.label}: ${error.message}`); }
  }
  button.disabled = false;
  renderHistory();
  if (done) toast(true, `Applied ${done} ${plural(done, 'change', 'changes')}. You can undo ${plural(done, 'it', 'them')} in the history.`);
  failed.forEach(message => toast(false, message));
}

function safeActions() {
  const seen = new Set();
  return (store.tick?.issues || []).flatMap(i => i.actions).filter(a => {
    const key = JSON.stringify([a.id, a.args]);
    if (!a.autoSafe || a.blocked || seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

function sensorDialog() {
  const facts = store.tick?.facts || {};
  openDialog(h('h2', null, 'CPU temperature'),
    h('p', null, 'Windows does not expose the CPU temperature to regular apps. Two things are needed:'),
    h('ol', { style: 'padding-left:20px;display:grid;gap:6px' },
      h('li', null, 'The PawnIO driver, used by the LibreHardwareMonitor library. ', facts.cpuSensorDriver ? h('strong', null, 'Installed.') : 'A winget window will open where you confirm the installation.'),
      h('li', null, 'Running FrameWise as administrator. ', facts.elevated ? h('strong', null, 'Done.') : null)),
    h('div', { class: 'row' }, h('button', { class: 'btn', onclick: closeDialog }, 'Close'),
      facts.cpuSensorDriver ? null : h('button', { class: 'btn', onclick: () => send('installSensorDriver') }, 'Install PawnIO'),
      facts.elevated ? null : h('button', { class: 'btn primary', onclick: elevate }, 'Run as administrator')));
}

async function elevate() {
  if (!await send('elevate')) toast(false, 'Administrator rights were not granted.');
}

function gamesDialog() {
  const pick = async id => {
    store.selected = id;
    closeDialog();
    await send('selectGame', { id });
  };
  const list = h('div', { class: 'games' }, store.library.map(g => h('button', { class: g.id === store.selected ? 'sel' : '', onclick: () => pick(g.id) }, h('span', null, g.name), h('small', null, g.platform))));
  openDialog(h('h2', null, 'Choose a game'),
    h('p', { class: 'muted' }, 'A running game is detected automatically. Here you can check a game’s settings and FPS estimate without launching it.'),
    store.library.length ? list : h('p', null, 'No installed games found.'),
    h('div', { class: 'row' },
      h('button', { class: 'btn', onclick: async e => { e.target.disabled = true; store.library = await send('rescan'); gamesDialog(); } }, 'Scan again'),
      store.selected ? h('button', { class: 'btn', onclick: () => pick(null) }, 'Clear selection') : null,
      h('button', { class: 'btn primary', onclick: closeDialog }, 'Close')));
}

function renderRail() {
  const t = store.tick;
  const game = t?.game;
  setText($('gameName'), game ? game.name : store.ready ? 'No game running' : 'Looking for a game');
  setText($('gameMeta'), game ? (game.running ? (game.foreground ? 'Running' : 'Running in background') : 'Preview, not running') : store.ready ? 'Choose from the list' : 'Starting sensors');
  $('gameDot').className = `game-dot${game?.running ? ' on' : ''}`;
  const count = t?.issues.filter(i => i.severity !== 'info').length || 0;
  const items = [['overview', 'Overview'], ['issues', 'Diagnosis'], ['settings', 'Game settings'], ['hardware', 'Hardware'], ['agent', 'AI assistant'], ['history', 'Change history']];
  mount($('nav'), [store.view, count], () => items.map(([id, label]) => h('button', { 'aria-current': id === store.view ? 'page' : null, onclick: () => show(id) }, icon(id), label, id === 'issues' && count ? h('span', { class: 'count' }, count) : null)));
  mount($('railFoot'), [t?.facts.elevated, store.ready], () => !store.ready || t?.facts.elevated ? '' : [h('span', null, 'Some measurements and actions are unavailable without administrator rights.'), h('button', { class: 'btn small', onclick: elevate }, 'Run as administrator')]);
}

function show(view) {
  store.view = view;
  for (const el of document.querySelectorAll('.view')) el.hidden = el.id !== `view-${view}`;
  $('main').scrollTop = 0;
  render();
}

function renderOverview() {
  const el = $('view-overview');
  const t = store.tick;
  if (!t) { mount(el, 'wait', () => h('p', { class: 'empty' }, 'Reading your hardware and looking for games. This takes a few seconds.')); return; }
  mount(el, 'overview', () => [
    h('div', { class: 'hero' }, h('div', { class: 'hero-copy', id: 'heroCopy' }), h('div', { class: 'gauge', id: 'gauge' })),
    h('div', { class: 'vitals', id: 'vitals' }),
    h('div', { class: 'two' },
      h('div', { class: 'block' }, h('header', null, h('h2', null, 'Frame time'), h('span', { class: 'muted', id: 'frameNote' })), h('div', { id: 'frameArea' })),
      h('div', { class: 'block', id: 'limits' })),
    h('div', { class: 'block', id: 'topIssues' })
  ]);

  const v = t.verdict;
  mount($('heroCopy'), [v.state, v.headline, v.explanation, !!t.game], () => {
    const [tone, label] = STATES[v.state];
    return [
      h('span', { class: 'state' }, tone === 'good' ? icon('good', 'var(--good)') : severity(tone), label),
      h('h1', null, v.headline), h('p', null, v.explanation),
      h('div', { class: 'hero-actions' },
        t.game ? h('button', { class: 'btn primary', onclick: () => { show('agent'); askAgent(`Check the performance of ${t.game.name}, find what is costing FPS and optimize what you can.`); } }, 'Optimize with AI') : h('button', { class: 'btn primary', onclick: gamesDialog }, 'Choose a game'),
        v.state === 'nofps' ? h('button', { class: 'btn', onclick: elevate }, 'Run as administrator') : h('button', { class: 'btn', onclick: () => show('issues') }, 'View diagnosis'))
    ];
  });

  renderGauge(t);
  renderVitals(t);
  renderFrames(t);
  renderLimits(t);

  const top = t.issues.slice(0, 3);
  if (mount($('topIssues'), issuesKey(top) + t.issues.length, () => [
    h('header', null, h('h2', null, top.length ? 'Top things to fix' : 'No issues found'), t.issues.length > 3 ? h('button', { class: 'link', onclick: () => show('issues') }, `All (${t.issues.length})`) : null),
    top.length ? issueList(top, false) : h('p', { class: 'muted' }, 'Your system settings and hardware look good.')])) return;
  updateEvidence($('topIssues'), top);
}

function renderGauge(t) {
  const el = $('gauge');
  const e = t.estimate;
  if (!e) {
    mount(el, 'none', () => [h('h2', null, 'Your PC'), h('dl', { class: 'specs' }, h('dt', null, 'CPU'), h('dd', null, store.specs.cpu), h('dt', null, 'Graphics card'), h('dd', null, store.specs.gpu), h('dt', null, 'Memory'), h('dd', null, `${store.specs.ramGb} GB ${store.specs.ramType}`), h('dt', null, 'Monitor'), h('dd', null, `${t.facts.desktopWidth}×${t.facts.desktopHeight}, ${t.facts.refreshRate} Hz`))]);
    return;
  }
  mount(el, 'gauge', () => [
    h('div', { class: 'gauge-top' },
      h('div', { class: 'big', id: 'gNowBox' }, h('span', { class: 'num', id: 'gNow' }), h('span', { class: 'cap', id: 'gNowCap' })),
      h('div', { class: 'big second' }, h('span', { class: 'num', id: 'gExp' }), h('span', { class: 'cap', id: 'gExpCap' }))),
    h('div', null, h('div', { class: 'scale', id: 'scale' }), h('div', { class: 'keys', id: 'scaleKeys' })),
    h('p', { class: 'muted', style: 'font-size:13px', id: 'gConf' })
  ]);
  const measured = t.frames && t.game.running ? t.frames.averageFps : null;
  $('gNowBox').hidden = measured === null;
  setText($('gNow'), fmt(measured));
  setText($('gNowCap'), measured === null ? '' : `FPS now, 1% low: ${fmt(t.frames.low1Percent)}`);
  setText($('gExp'), fmt(e.expected));
  setText($('gExpCap'), `FPS expected, range ${fmt(e.low)}–${fmt(e.high)}`);
  setText($('gConf'), `Estimate confidence: ${e.confidence} (${e.confidenceReason}).${e.capReason ? ` FPS is limited by ${e.capReason}.` : ''}`);
  const top = Math.max(e.high, measured || 0, t.facts.refreshRate) * 1.12;
  const step = [10, 20, 30, 50, 100, 200].find(s => top / s <= 6) || 500;
  const max = Math.ceil(top / step) * step;
  const at = value => `${Math.min(100, value / max * 100)}%`;
  mount($('scale'), [max, e.low, e.high, t.facts.refreshRate], () => [
    h('div', { class: 'track' }), h('div', { class: 'band', style: `left:${at(e.low)};width:max(4px, calc(${at(e.high)} - ${at(e.low)}))` }),
    h('div', { class: 'hz', style: `left:${at(t.facts.refreshRate)}` }), h('div', { class: 'mark', id: 'scaleMark' }),
    Array.from({ length: Math.round(max / step) + 1 }, (_, i) => h('span', { class: `tick${i === 0 ? ' first' : i * step === max ? ' last' : ''}`, style: `left:${at(i * step)}` }, i * step))]);
  $('scaleMark').hidden = measured === null;
  $('scaleMark').style.left = at(measured || 0);
  mount($('scaleKeys'), [measured === null, t.facts.refreshRate], () => [measured === null ? null : h('span', null, h('i', { class: 'm' }), 'Measured'), h('span', null, h('i'), 'Expected range'), h('span', null, h('i', { class: 'h' }), `Monitor, ${t.facts.refreshRate} Hz`)]);
}

function renderVitals(t) {
  const hw = t.hardware;
  mount($('vitals'), 'vitals', () => [['cpu', 'CPU'], ['gpu', 'Graphics card'], ['vram', 'Video memory'], ['ram', 'RAM']].map(([id, label]) =>
    h('div', { class: 'vital' }, h('header', null, h('b', null, label)), h('div', { class: 'pair' }, h('span', { class: 'num main', id: `v-${id}` }), h('span', { class: 'num temp', id: `t-${id}` })), svgSpark(id), h('div', { class: 'sub', id: `s-${id}` }))));
  setText($('v-cpu'), `${fmt(hw.cpuLoad)}%`);
  setText($('v-gpu'), hw.gpuLoad === null ? '—' : `${fmt(hw.gpuLoad)}%`);
  setText($('v-vram'), hw.vramTotalMb ? `${fmt(hw.vramUsedMb / hw.vramTotalMb * 100)}%` : '—');
  setText($('v-ram'), hw.ramTotalGb ? `${fmt(hw.ramUsedGb / hw.ramTotalGb * 100)}%` : '—');
  temperature($('t-cpu'), hw.cpuTemp, store.specs.cpu.includes('X3D') ? 78 : 85, store.specs.cpu.includes('X3D') ? 88 : 95, true);
  temperature($('t-gpu'), hw.gpuTemp, 80, 87);
  setText($('s-cpu'), [hw.cpuClockMhz ? `${fmt(hw.cpuClockMhz / 1000, 1)} GHz` : null, hw.cpuPowerW ? `${fmt(hw.cpuPowerW)} W` : null, `busiest thread ${fmt(hw.cpuMaxThread)}%`].filter(Boolean).join(', '));
  setText($('s-gpu'), [hw.gpuClockMhz ? `${fmt(hw.gpuClockMhz)} MHz` : null, hw.gpuPowerW ? `${fmt(hw.gpuPowerW)}${hw.gpuPowerLimitW ? ` of ${fmt(hw.gpuPowerLimitW)}` : ''} W` : null].filter(Boolean).join(', '));
  setText($('s-vram'), hw.vramTotalMb ? `${gb(hw.vramUsedMb)} of ${gb(hw.vramTotalMb)} GB` : 'no data');
  setText($('s-ram'), `${fmt(hw.ramUsedGb, 1)} of ${fmt(hw.ramTotalGb, 1)} GB`);
  for (const id of ['cpu', 'gpu', 'vram', 'ram']) sparkline($(`k-${id}`), store.trend[id], 100);
}

function svgSpark(id) { return svg('svg', { class: 'spark', id: `k-${id}`, 'aria-hidden': 'true' }); }

function temperature(el, value, warm, hot, explain) {
  const level = value === null ? 'none' : value >= hot ? 'critical' : value >= warm ? 'warning' : 'ok';
  if (level === 'none') { mount(el, 'none', () => explain ? h('button', { class: 'link', style: 'font:13px var(--body)', onclick: sensorDialog }, 'Enable temperature') : ''); return; }
  mount(el, level, () => [h('span', null), level === 'ok' ? null : severity(level)]);
  setText(el.firstChild, `${fmt(value)}°C`);
}

function renderFrames(t) {
  const has = t.frameTimes.length > 30;
  const reason = !t.game?.running ? 'The chart appears once a game is running.' : !t.frameTracking ? 'Frame measurement requires administrator rights.' : 'Waiting for frames from the game. Minimized games often stop rendering.';
  mount($('frameArea'), has ? 'chart' : reason, () => has ? h('div', { class: 'chart', id: 'frameChart' }) : h('p', { class: 'empty' }, reason));
  setText($('frameNote'), has && t.frames ? `${t.frames.api}, average ${fmt(t.frames.frameTimeMs, 1)} ms, stutters: ${t.frames.stutterCount}` : '');
  if (has) frameChart($('frameChart'), t.frameTimes);
}

function renderLimits(t) {
  const e = t.estimate;
  if (!e) {
    mount($('limits'), [store.library.length], () => [h('header', null, h('h2', null, 'Games found')), h('p', { class: 'muted' }, `${store.library.length} ${plural(store.library.length, 'game', 'games')} on this PC.`), h('div', null, h('button', { class: 'btn', onclick: gamesDialog }, 'Show list'))]);
    return;
  }
  mount($('limits'), [e.gpuLimit, e.cpuLimit, e.limiter], () => {
    const max = Math.max(e.gpuLimit, e.cpuLimit);
    const row = (label, value, tight) => h('div', { class: 'limit-row' }, h('div', null, h('span', null, label), h('b', { class: 'num' }, `${fmt(value)} FPS`)), h('div', { class: `bar${tight ? '' : ' dim'}` }, h('i', { style: `width:${value / max * 100}%` })));
    return [h('header', null, h('h2', null, 'What limits FPS')),
      h('div', { class: 'limit' }, row('Graphics card', e.gpuLimit, e.gpuLimit <= e.cpuLimit), row('CPU', e.cpuLimit, e.cpuLimit < e.gpuLimit)),
      h('p', { class: 'muted', style: 'font-size:13px' }, e.limiter === 'cap' ? `Both components have headroom. The limit is ${e.capReason}.` : `Estimated ceiling of each component at these settings. The shorter bar (${e.gpuLimit <= e.cpuLimit ? 'graphics card' : 'CPU'}) sets the result.`)];
  });
}

const issuesKey = issues => JSON.stringify(issues.map(i => [i.id, i.severity, i.title, i.cause, i.actions.map(a => [a.label, a.blocked])]));

function updateEvidence(root, issues) {
  for (const issue of issues) setText(root.querySelector(`[data-evidence="${issue.id}"]`), issue.evidence);
}

function issueList(issues, full) {
  return h('div', { class: 'issues' }, issues.map(issue => {
    const blocked = [...new Set(issue.actions.filter(a => a.blocked).map(a => a.blocked))];
    return h('article', { class: `issue${issue.cause ? ' cause' : ''}` },
      h('div', { class: 'body' },
        h('h3', null, severity(issue.severity), issue.title),
        issue.cause ? h('strong', null, 'Likely main cause') : null,
        h('p', null, issue.detail),
        h('div', { class: 'facts' }, h('span', null, 'Detected: ', h('b', { 'data-evidence': issue.id }, issue.evidence)), issue.gain ? h('span', null, 'Possible gain: ', h('b', null, issue.gain)) : null),
        issue.steps.length ? h('details', { open: full && issue.actions.length === 0 && issue.severity !== 'info' }, h('summary', null, 'What you can do yourself'), h('ol', null, issue.steps.map(s => h('li', null, s)))) : null),
      h('div', { class: 'acts' }, issue.actions.map(a => h('button', { class: 'btn small wrap', disabled: !!a.blocked, onclick: e => applyAction(a, e.currentTarget) }, a.label)), blocked.map(b => h('span', { class: 'why' }, b))));
  }));
}

function renderIssues() {
  const t = store.tick;
  if (!t) return;
  const safe = safeActions();
  const el = $('view-issues');
  if (!mount(el, issuesKey(t.issues) + safe.length, () => [
    h('div', { class: 'head' }, h('div', null, h('h1', null, 'Diagnosis'), h('p', null, t.game ? `Results for ${t.game.name} and the whole system, most important first.` : 'System status. Once a game is running, its performance analysis appears here too.')),
      h('div', { class: 'hero-actions', style: 'padding:0;margin:0' },
        safe.length ? h('button', { class: 'btn', onclick: e => applySafe(e.currentTarget) }, `Apply safe fixes (${safe.length})`) : null,
        h('button', { class: 'btn primary', onclick: () => { show('agent'); askAgent('Review the detected issues and take the actions that will really improve performance.'); } }, 'Hand over to AI'))),
    t.issues.length ? issueList(t.issues, true) : h('p', { class: 'empty' }, 'No issues found.')])) updateEvidence(el, t.issues);
}

function renderSettings() {
  const t = store.tick;
  if (!t) return;
  const c = t.config;
  mount($('view-settings'), [t.game?.name, t.game?.running, c], () => {
    if (!t.game) return [h('div', { class: 'head' }, h('div', null, h('h1', null, 'Game settings'), h('p', null, 'Start a game or choose one from the list to see its graphics settings.'))), h('div', null, h('button', { class: 'btn primary', onclick: gamesDialog }, 'Choose a game'))];
    const yes = value => value === null || value === undefined ? 'unknown' : value ? 'on' : 'off';
    const entry = (label, value) => h('div', null, h('dt', null, label), h('dd', null, value));
    return [
      h('div', { class: 'head' }, h('div', null, h('h1', null, `Settings: ${t.game.name}`), h('p', null, c.file ? `Read from ${c.source}. A backup is made before every change.` : `${c.source}. The estimate assumes high settings.`))),
      h('dl', { class: 'summary' }, entry('Resolution', `${c.width}×${c.height}${c.resolutionFromDesktop ? ' (desktop)' : ''}`), entry('Mode', c.displayMode || 'unknown'), entry('VSync', yes(c.vSync)), entry('FPS cap', c.fpsCap ? fmt(c.fpsCap) : 'none'), c.items.some(i => i.kind === 'raytracing') || c.rayTracing ? entry('Ray tracing', yes(c.rayTracing)) : null, entry('Upscaling', c.upscaler || 'none'), c.frameGeneration ? entry('Frame generation', 'on') : null, c.qualityKnown ? entry('Detail level', `${fmt(c.quality * 100)}%`) : null),
      c.items.length ? h('div', { class: 'block' }, t.game.running ? h('p', { class: 'muted' }, 'Close the game to change settings. A running game would overwrite the file on exit.') : null,
        h('table', null, h('thead', null, h('tr', null, ['Setting', 'Level', 'FPS impact', 'Value'].map(x => h('th', null, x)))), h('tbody', null, c.items.map(settingRow(t.game.running))))) : null
    ];
  });
}

const settingRow = running => item => {
  const steps = Math.max(1, item.options.length - 1);
  const known = item.options.some(o => o.raw.toLowerCase() === item.raw.toLowerCase());
  const editable = item.editable && item.options.length > 0;
  return h('tr', null, h('td', null, item.label),
    h('td', null, item.level === null || ['vsync', 'cap', 'info'].includes(item.kind) ? '' : h('div', { class: 'level', role: 'img', 'aria-label': `${Math.round(item.level * 100)}%` }, Array.from({ length: steps }, (_, i) => h('i', { class: item.level * steps > i + .01 ? 'on' : '' })))),
    h('td', { class: 'muted' }, item.impact || '—'),
    h('td', null, editable ? h('select', { disabled: running, 'aria-label': item.label, onchange: async e => { const select = e.currentTarget; await applyAction({ id: 'change_game_setting', args: { setting: item.id, value: select.value } }, null); } },
      known ? null : h('option', { value: item.raw, selected: true }, item.display), item.options.map(o => h('option', { value: o.raw, selected: o.raw.toLowerCase() === item.raw.toLowerCase() }, o.label))) : item.display));
};

function renderHardware() {
  const t = store.tick;
  const s = store.specs;
  if (!t || !s) return;
  mount($('view-hardware'), 'hardware', () => {
    const modules = s.ramModules.map(m => `${m.slot}: ${m.sizeGb} GB, ${m.configuredMts} MT/s${m.ratedMts && m.ratedMts > m.configuredMts ? ` (rated ${m.ratedMts})` : ''}`);
    const row = (label, main, ...more) => [h('dt', null, label), h('dd', null, main, more.filter(Boolean).map(x => h('small', null, x)))];
    return [
      h('div', { class: 'head' }, h('div', null, h('h1', null, 'Hardware'), h('p', null, s.os))),
      h('div', { class: 'two' },
        h('div', { class: 'block' }, h('h2', null, 'System'), h('dl', { class: 'specs' },
          row('CPU', s.cpu, `${s.cores} ${plural(s.cores, 'core', 'cores')}, ${s.threads} ${plural(s.threads, 'thread', 'threads')}`),
          row('Graphics card', s.gpu, `${fmt(s.vramGb)} GB, driver ${s.gpuDriver}${s.gpuDriverDate ? ` from ${new Date(s.gpuDriverDate).toLocaleDateString('en-GB', { day: 'numeric', month: 'short', year: 'numeric' })}` : ''}`),
          row('RAM', `${s.ramGb} GB ${s.ramType}`, ...modules),
          row('Motherboard', s.motherboard, `BIOS ${s.bios}`),
          s.disks.map(d => row(`Drive ${d.letters.map(l => `${l}:`).join(' ')}`, d.name, `${d.bus} ${d.media}, ${fmt(d.sizeGb)} GB`)))),
        h('div', { class: 'block' }, h('h2', null, 'Sensors'), h('table', null, h('tbody', { id: 'sensors' })))),
      h('div', { class: 'block' }, h('header', null, h('h2', null, 'CPU threads')), h('div', { class: 'threads', id: 'threads' })),
      h('div', { class: 'block' }, h('header', null, h('h2', null, 'Background programs'), h('span', { class: 'muted' }, 'game not included')), h('table', null, h('thead', null, h('tr', null, h('th', null, 'Program'), h('th', { class: 'r' }, 'CPU'), h('th', { class: 'r' }, 'GPU'), h('th', { class: 'r' }, 'RAM'))), h('tbody', { id: 'processes' })))
    ];
  });
  const hw = t.hardware;
  const sensors = [['CPU temperature', hw.cpuTemp, '°C'], ['CPU clock', hw.cpuClockMhz, ' MHz'], ['CPU power', hw.cpuPowerW, ' W'], ['GPU temperature', hw.gpuTemp, '°C'], ['GPU hotspot', hw.gpuHotspot, '°C'], ['GPU clock', hw.gpuClockMhz, ' MHz'], ['GPU power', hw.gpuPowerW, ' W'], ['GPU fan', hw.gpuFanPercent, '%'], ['PCIe link', hw.pcieWidth ? `${hw.pcieGen}.0 x${hw.pcieWidth}` : null, ''], ['Drive temperature', hw.diskTemp, '°C']];
  $('sensors').replaceChildren(...sensors.map(([label, value, unit]) => h('tr', null, h('td', null, label), h('td', { class: 'r' }, value === null || value === undefined ? 'unavailable' : typeof value === 'string' ? value : `${fmt(value)}${unit}`))));
  mount($('threads'), [hw.cpuThreads.length], () => hw.cpuThreads.map((_, i) => h('div', null, h('i'))));
  [...$('threads').children].forEach((cell, i) => { cell.firstChild.style.height = `${hw.cpuThreads[i]}%`; cell.title = `Thread ${i + 1}: ${fmt(hw.cpuThreads[i])}%`; });
  $('processes').replaceChildren(...t.processes.slice(0, 10).map(p => h('tr', null, h('td', null, p.description, p.count > 1 ? h('span', { class: 'muted' }, ` ×${p.count}`) : null), h('td', { class: 'r' }, `${fmt(p.cpuPercent, 1)}%`), h('td', { class: 'r' }, `${fmt(p.gpuPercent, 1)}%`), h('td', { class: 'r' }, `${gb(p.ramMb)} GB`))));
}

function renderHistory() {
  mount($('view-history'), store.history, () => [
    h('div', { class: 'head' }, h('div', null, h('h1', null, 'Change history'), h('p', null, 'Everything the app or the assistant has changed. Most changes can be undone.'))),
    store.history.length ? h('table', null, h('thead', null, h('tr', null, h('th', null, 'When'), h('th', null, 'Change'), h('th', null, 'By'), h('th', { class: 'r' }, 'FPS before'), h('th', null, ''))), h('tbody', null, store.history.map(r => h('tr', null,
      h('td', { class: 'muted' }, new Date(r.time).toLocaleString('en-GB', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })),
      h('td', null, r.title, h('div', { class: 'muted', style: 'font-size:13px' }, r.message)), h('td', null, r.by === 'ai' ? 'AI assistant' : 'You'), h('td', { class: 'r' }, fmt(r.fpsBefore)),
      h('td', { class: 'r' }, r.reverted ? h('span', { class: 'muted' }, 'Undone') : r.reversible ? h('button', { class: 'btn small', onclick: () => revert(r.id) }, 'Undo') : ''))))) : h('p', { class: 'empty' }, 'Nothing has been changed yet. Actions you apply from the diagnosis appear here.')
  ]);
}

function render() {
  renderRail();
  ({ overview: renderOverview, issues: renderIssues, settings: renderSettings, hardware: renderHardware, agent: renderAgent, history: renderHistory })[store.view]();
}
