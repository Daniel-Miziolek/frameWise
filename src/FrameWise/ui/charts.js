const tip = document.getElementById('tip');

function showTip(x, y, value, label) {
  tip.replaceChildren(h('b', null, value), label);
  tip.hidden = false;
  const box = tip.getBoundingClientRect();
  tip.style.left = `${Math.min(x + 14, innerWidth - box.width - 8)}px`;
  tip.style.top = `${Math.max(8, y - box.height - 12)}px`;
}

function hideTip() { tip.hidden = true; }

function sparkline(el, values, max) {
  const width = 200, height = 36, count = 60;
  const points = values.slice(-count);
  const x = i => width - (points.length - 1 - i) * (width / (count - 1));
  const y = v => height - 2 - Math.min(1, Math.max(0, v / max)) * (height - 4);
  const line = points.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('');
  el.setAttribute('viewBox', `0 0 ${width} ${height}`);
  el.setAttribute('preserveAspectRatio', 'none');
  if (points.length < 2) { el.replaceChildren(); return; }
  el.replaceChildren(
    svg('path', { d: `${line}L${width} ${height}L${x(0).toFixed(1)} ${height}Z`, fill: 'var(--accent)', 'fill-opacity': .1 }),
    svg('path', { d: line, fill: 'none', stroke: 'var(--accent)', 'stroke-width': 2, 'vector-effect': 'non-scaling-stroke', 'stroke-linejoin': 'round' }));
}

function frameChart(el, times) {
  const box = el.getBoundingClientRect();
  if (box.width < 50) return;
  const width = box.width, height = box.height, left = 46, right = 8, top = 10, bottom = 22;
  const sorted = [...times].sort((a, b) => a - b);
  const limit = Math.max(sorted[Math.floor(sorted.length * .98)] * 1.35, 8);
  const step = [2, 5, 10, 20, 50, 100, 200].find(s => limit / s <= 4) || 500;
  const max = Math.ceil(limit / step) * step;
  const x = i => left + i / (times.length - 1) * (width - left - right);
  const y = v => height - bottom - Math.min(v, max) / max * (height - top - bottom);
  const grid = [];
  for (let v = 0; v <= max; v += step)
    grid.push(svg('line', { x1: left, x2: width - right, y1: y(v), y2: y(v), stroke: v ? 'var(--line)' : 'var(--line-strong)' }), svg('text', { x: left - 8, y: y(v) + 4, 'text-anchor': 'end' }, `${v} ms`));
  const path = times.map((v, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)} ${y(v).toFixed(1)}`).join('');
  const cross = svg('line', { y1: top, y2: height - bottom, stroke: 'var(--text-3)', visibility: 'hidden' });
  const root = svg('svg', { viewBox: `0 0 ${width} ${height}`, role: 'img', 'aria-label': 'Recent frame times in milliseconds' }, grid,
    svg('path', { d: path, fill: 'none', stroke: 'var(--accent)', 'stroke-width': 2, 'stroke-linejoin': 'round' }), cross,
    svg('text', { x: left, y: height - 5 }, `${times.length} frames ago`), svg('text', { x: width - right, y: height - 5, 'text-anchor': 'end' }, 'now'));
  el.replaceChildren(root);
  const hover = event => {
    const index = Math.round((event.clientX - box.left - left) / (width - left - right) * (times.length - 1));
    if (index < 0 || index >= times.length) { cross.setAttribute('visibility', 'hidden'); return hideTip(); }
    cross.setAttribute('x1', x(index));
    cross.setAttribute('x2', x(index));
    cross.setAttribute('visibility', 'visible');
    showTip(event.clientX, event.clientY, `${fmt(times[index], 1)} ms`, `equals ${fmt(1000 / times[index])} FPS`);
  };
  el.onpointermove = event => { el._pointer = event; hover(event); };
  el.onpointerleave = () => { el._pointer = null; cross.setAttribute('visibility', 'hidden'); hideTip(); };
  if (el._pointer) hover(el._pointer);
}
