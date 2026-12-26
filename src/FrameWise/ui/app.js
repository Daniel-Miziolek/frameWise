function accept(data) {
  store.ready = data.ready;
  store.specs = data.specs;
  store.library = data.library;
  store.history = data.history;
  store.settings = data.settings;
  store.elevated = data.elevated;
}

function trend(name, value) {
  const list = store.trend[name];
  list.push(value || 0);
  if (list.length > 60) list.shift();
}

on('ready', data => { accept(data); render(); });
on('tick', data => {
  if (!store.ready) return;
  store.tick = data;
  const hw = data.hardware;
  trend('cpu', hw.cpuLoad);
  trend('gpu', hw.gpuLoad);
  trend('vram', hw.vramTotalMb ? hw.vramUsedMb / hw.vramTotalMb * 100 : 0);
  trend('ram', hw.ramTotalGb ? hw.ramUsedGb / hw.ramTotalGb * 100 : 0);
  if (!document.hidden) render();
});

$('gameSwitch').addEventListener('click', () => { if (store.ready) gamesDialog(); });
$('dialog').addEventListener('click', e => { if (e.target === e.currentTarget) closeDialog(); });
document.addEventListener('visibilitychange', () => { if (!document.hidden) render(); });

if (host) {
  render();
  send('init').then(data => { accept(data); render(); });
} else {
  $('view-overview').textContent = 'This interface only works inside the FrameWise app.';
}
