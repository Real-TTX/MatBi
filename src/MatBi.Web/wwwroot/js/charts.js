/* Draws what the server put into data-chart (ChartPicture.cs), with ECharts (wwwroot/lib/echarts, Apache licence) and the colours from css/board.css, and again when light or dark changes.
   The words and numbers come finished from the server. Beside every picture there is a table with the same numbers for everybody who cannot see it. */

import { every, written } from './axis.js';

const still = window.matchMedia('(prefers-reduced-motion: reduce)');
const language = document.documentElement.lang === 'de' ? 'de-DE' : 'en-GB';
const drawn = new Map();

// a token may hold color-mix() or oklch(), which a canvas in ECharts cannot blend, or be half transparent: let the browser say what it is on a card
const probe = document.createElement('canvas').getContext('2d', { willReadFrequently: true });
function colour(name) {
  const part = document.createElement('span');
  part.hidden = true;
  document.body.append(part);
  probe.clearRect(0, 0, 1, 1);
  for (const token of ['--mat-surface', name]) {
    part.style.color = `var(${token})`;
    probe.fillStyle = window.getComputedStyle(part).color;
    probe.fillRect(0, 0, 1, 1);
  }
  part.remove();
  return [...probe.getImageData(0, 0, 1, 1).data].slice(0, 3);
}
const wide = (text, font) => { probe.font = font; return probe.measureText(text).width; };
const css = (c, alpha = 1) => `rgba(${c.join(',')},${alpha})`;
const mix = (a, b, share) => a.map((x, i) => Math.round(x * share + b[i] * (1 - share)));

let inks = null;
function palette() {
  inks ??= {
    series: [1, 2, 3, 4, 5, 6].map(x => colour(`--bi-${x}`)), rest: colour('--bi-rest'), ground: colour('--mat-surface'), text: colour('--mat-text'), muted: colour('--mat-text-muted'), line: colour('--mat-border'),
    font: window.getComputedStyle(document.body).fontFamily,
  };
  return inks;
}

function axisNumber(unit) {
  if (unit?.percent) {
    const percent = new Intl.NumberFormat(language, { style: 'percent', maximumFractionDigits: 1 });
    return value => percent.format(value);
  }
  return value => new Intl.NumberFormat(language, { notation: Math.abs(value) >= 10000 ? 'compact' : 'standard', maximumFractionDigits: 2 }).format(value);
}

/** Every name keeps its colour while the same tile is filtered: what was there first has the first colour. */
function slots(place, names) {
  const known = drawn.get(place).slots;
  const free = () => { for (let i = 0; ; i++) { if (![...known.values()].includes(i)) { return i; } } };
  for (const name of names) {
    if (!known.has(name)) {
      if (known.size >= 6) { for (const old of [...known.keys()]) { if (!names.includes(old)) { known.delete(old); break; } } }
      known.set(name, free());
    }
  }
  return known;
}

function tip(ink, data) {
  const rich = { h: { color: css(ink.muted), fontSize: 12, padding: [0, 0, 4, 0] }, n: { color: css(ink.text), fontSize: 13, padding: [2, 12, 2, 4] }, v: { color: css(ink.text), fontSize: 13, fontWeight: 'bold', align: 'right', padding: [2, 0, 2, 0] } };
  return { renderMode: 'richText', confine: true, backgroundColor: css(ink.ground), borderColor: css(ink.line), borderWidth: 1, padding: [8, 12], textStyle: { color: css(ink.text), fontFamily: ink.font, fontSize: 13, rich }, extraCssText: '', ...data };
}
const clean = text => String(text).replaceAll('{', '(').replaceAll('}', ')').replaceAll('|', '/');
const line = (marker, name, value) => `${marker}{n|${clean(name)}}    {v|${clean(value)}}`;

function options(data, place) {
  const ink = palette(), width = place.clientWidth, height = place.clientHeight, narrow = width < 420, small = height < 220;
  const label = { color: css(ink.muted), fontFamily: ink.font, fontSize: 12, hideOverlap: true };
  const base = { animation: !still.matches, animationDuration: 280, animationDurationUpdate: 280, textStyle: { fontFamily: ink.font } };
  if (data.type === 'ring') { return { ...base, ...ring(data, place, ink, width, height) }; }
  if (data.type === 'scatter') { return { ...base, ...scatter(data, place, ink, label, narrow) }; }

  const chosen = new Set(data.chosen ?? []);
  const known = slots(place, data.series.filter(x => !x.rest && !x.before).map(x => x.name));
  const units = data.units ?? [], two = units.length > 1;
  const plain = data.series.filter(x => !x.before).length;
  let last = null;
  const series = data.series.map((one, index) => {
    const isLine = data.type === 'line' || one.line;
    const own = one.rest ? ink.rest : ink.series[(known.get(one.before ? last : one.name) ?? 0) % 6];
    if (!one.before) { last = one.name; }
    const paint = one.before ? mix(own, ink.ground, isLine ? 0.55 : 0.4) : own;
    const common = { name: one.name, yAxisIndex: data.lying ? 0 : one.axis ?? 0, emphasis: { focus: 'none', disabled: false }, blur: {}, cursor: data.points ? 'pointer' : 'default', stack: data.stacked && !isLine || data.stacked && data.type === 'line' ? `s${one.before ? 'b' : 'a'}` : undefined };
    const marks = { show: !!data.marks && !one.before, color: css(ink.text), fontFamily: ink.font, fontSize: 11, formatter: hit => one.texts[hit.dataIndex] };
    if (isLine) {
      const lonely = one.values.map((v, i) => v != null && one.values[i - 1] == null && one.values[i + 1] == null);
      return {
        ...common, type: 'line', connectNulls: false, symbol: 'circle', symbolSize: (_, hit) => chosen.has(hit.dataIndex) ? 11 : lonely[hit.dataIndex] || one.values.length <= 31 ? 7 : 0, showSymbol: true, z: 4,
        data: one.values, lineStyle: { width: 2.25, type: one.before ? [5, 4] : 'solid', color: css(paint) }, itemStyle: { color: css(paint), borderColor: css(ink.ground), borderWidth: 1.5 },
        areaStyle: data.area && !one.before ? { color: data.stacked ? css(paint, 0.35) : { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: css(paint, plain > 1 ? 0.18 : 0.28) }, { offset: 1, color: css(paint, 0.02) }] } } : undefined,
        label: { ...marks, position: 'top' }, labelLayout: { hideOverlap: true },
      };
    }
    // the end of a bar is round, and in a stack only the last part of it
    const outer = i => !data.stacked || !data.series.slice(index + 1).some(x => !x.line && !!x.before === !!one.before && x.values[i]);
    return {
      ...common, type: 'bar', barMaxWidth: 46, barGap: '12%', barCategoryGap: data.lying ? '32%' : '36%', itemStyle: { color: css(paint), borderColor: css(ink.ground), borderWidth: data.stacked ? 1 : 0 },
      data: one.values.map((v, i) => ({ value: v, itemStyle: { color: css(i === data.other && plain === 1 ? one.before ? mix(ink.rest, ink.ground, 0.4) : ink.rest : paint, chosen.size && (!chosen.has(i) || data.chosenPart && one.point !== data.chosenPart) ? 0.35 : 1), borderRadius: outer(i) ? data.lying ? [0, 4, 4, 0] : v < 0 ? [0, 0, 4, 4] : [4, 4, 0, 0] : 0 } })),
      label: { ...marks, position: data.stacked ? 'inside' : data.lying ? 'right' : 'top', color: data.stacked ? css(ink.ground) : css(ink.text) }, labelLayout: { hideOverlap: true },
    };
  });
  const legend = data.series.length > 1 || data.series.some(x => x.point);
  const names = {
    type: 'category', data: data.labels, boundaryGap: data.type !== 'line' || data.labels.length < 2, inverse: !!data.lying, axisTick: { show: false }, axisLine: { lineStyle: { color: css(ink.line) } },
    axisLabel: { ...label, ...(data.lying ? { width: Math.round(Math.min(170, width * 0.36)), overflow: 'truncate', color: css(ink.text) } : { rotate: 0, width: Math.max(64, width / data.labels.length - 8), overflow: 'truncate', interval: 0, alignMaxLabel: data.type === 'line' ? 'right' : undefined }) },
  };
  if (data.time && !data.lying) { // the numbers beside the axis take some 48 of the width
    const count = data.labels.length, step = every(count, width - 48 * (two ? 2 : 1), Math.max(...data.labels.map(x => wide(x, `12px ${ink.font}`)), 0), !names.boundaryGap);
    Object.assign(names.axisLabel, { width: undefined, overflow: undefined, hideOverlap: false, interval: at => written(at, count, step) });
  }
  if (!data.lying && !data.time && data.labels.length * 44 > width) { Object.assign(names.axisLabel, { rotate: 40, width: 84, interval: 'auto' }); }
  const value = (unit, i) => ({
    type: 'value', splitNumber: small || data.lying && narrow ? 3 : 5, position: i ? 'right' : undefined, splitLine: { show: !i, lineStyle: { color: css(ink.line) } }, axisLabel: { ...label, formatter: axisNumber(unit) }, axisLine: { show: false }, axisTick: { show: false },
    ...(two ? { name: clean(unit.name), nameLocation: 'end', nameGap: 10, nameTextStyle: { ...label, align: i ? 'right' : 'left', width: width / 2 - 60, overflow: 'truncate' } } : {}),
  });
  const values = units.length ? units.map(value) : [value(null, 0)];
  return {
    ...base, legend: legendOf(ink, legend, data.series.map(x => x.name)), series,
    grid: { left: 4, right: data.lying ? data.marks ? 56 : 26 : 12, top: (legend ? 34 : 10) + (two ? 22 : 0) + (data.marks && !data.lying && !legend ? 10 : 0), bottom: 2, containLabel: true },
    xAxis: data.lying ? values[0] : names, yAxis: data.lying ? names : values,
    tooltip: tip(ink, {
      trigger: 'axis', axisPointer: { type: data.type === 'line' ? 'line' : 'shadow', lineStyle: { color: css(ink.muted), type: 'solid', width: 1 }, shadowStyle: { color: css(ink.muted, 0.1) } },
      formatter: hits => {
        const at = hits[0].dataIndex;
        return [`{h|${clean(data.labels[at])}}`, ...hits.filter(hit => hits.length < 7 || data.series[hit.seriesIndex].values[at] != null).map(hit => line(hit.marker, data.series[hit.seriesIndex].name, data.series[hit.seriesIndex].texts[at]))].join('\n');
      },
    }),
  };
}

function legendOf(ink, show, names) {
  return { show, data: names, top: 0, left: 0, right: 0, type: 'scroll', icon: 'roundRect', itemWidth: 10, itemHeight: 10, itemGap: 14, selectedMode: false, textStyle: { color: css(ink.text), fontFamily: ink.font, fontSize: 12 }, pageTextStyle: { color: css(ink.muted) }, pageIconColor: css(ink.text), pageIconInactiveColor: css(ink.line), pageIconSize: 11 };
}

function ring(data, place, ink, width, height) {
  const one = data.series[0], rests = data.labels.map((_, i) => i === data.other), known = slots(place, data.labels.filter((_, i) => !rests[i])), chosen = new Set(data.chosen ?? []);
  const total = one.values.reduce((sum, v) => sum + Math.max(0, v ?? 0), 0), share = new Intl.NumberFormat(language, { style: 'percent', maximumFractionDigits: total ? 1 : 0 });
  const beside = width > height * 1.35 && width > 300;
  let lines = 1, used = 0; // how many lines the names take below the ring
  for (const name of data.labels) { const wide = Math.min(150, name.length * 7) + 30; if (used + wide > width) { lines++; used = 0; } used += wide; }
  const size = beside ? Math.min(height, width * 0.5) : Math.min(width, height - lines * 22 - 14);
  const center = beside ? [size / 2, height / 2] : [width / 2, size / 2 + 2], outer = Math.max(20, size / 2 - 4), inner = outer * 0.66;
  const items = one.values.map((v, i) => ({ value: Math.max(0, v ?? 0), name: data.labels[i], itemStyle: { color: css(rests[i] ? ink.rest : ink.series[(known.get(data.labels[i]) ?? 0) % 6], chosen.size && !chosen.has(i) ? 0.35 : 1) } }));
  return {
    title: data.total && inner > 34 ? { text: clean(data.total), subtext: inner > 48 ? clean(one.name) : '', left: center[0], top: center[1], textAlign: 'center', textVerticalAlign: 'middle', itemGap: 2, padding: 0,
      textStyle: { color: css(ink.text), fontFamily: ink.font, fontSize: Math.min(22, Math.max(12, inner * 2.1 / Math.max(5, data.total.length) * 1.35)), fontWeight: 700 }, subtextStyle: { color: css(ink.muted), fontFamily: ink.font, fontSize: 12, width: inner * 1.6, overflow: 'truncate' } } : undefined,
    legend: { ...legendOf(ink, true, data.labels), ...(beside ? { orient: 'vertical', left: size + 20, right: 4, top: 'middle', itemGap: 10 } : { type: 'plain', top: undefined, bottom: 0, left: 'center', right: undefined, width, itemGap: 12 }),
      formatter: name => { const i = data.labels.indexOf(name), text = total ? share.format(items[i].value / total) : ''; return beside ? `{n|${clean(name)}} {s|${text}}` : clean(name); },
      textStyle: { color: css(ink.text), fontFamily: ink.font, fontSize: 12, rich: { n: { width: beside ? Math.max(40, Math.min(150, width - size - 110)) : undefined, overflow: 'truncate', ellipsis: '…' }, s: { color: css(ink.muted), align: 'right' } } } },
    tooltip: tip(ink, { trigger: 'item', formatter: hit => [`{h|${clean(data.labels[hit.dataIndex])}}`, line(hit.marker, one.name, one.texts[hit.dataIndex]) + (total ? `{n|   ${share.format(items[hit.dataIndex].value / total)}}` : '')].join('\n') }),
    series: [{ type: 'pie', cursor: 'pointer', radius: [inner, outer], center, padAngle: items.filter(x => x.value).length > 1 ? 1.2 : 0, itemStyle: { borderRadius: 3 }, data: items, emphasis: { scale: true, scaleSize: 3 },
      label: data.marks ? { show: true, position: 'inside', color: '#fff', fontFamily: ink.font, fontSize: 11, formatter: hit => hit.percent >= 7 ? share.format(hit.percent / 100) : '' } : { show: false }, labelLine: { show: false } }],
  };
}

function scatter(data, place, ink, label, narrow) {
  const known = slots(place, data.series.filter(x => !x.rest).map(x => x.name)), sizes = (data.sizes ?? []).map(x => Math.max(0, x ?? 0)), most = Math.max(...sizes, 0), chosen = new Set(data.chosen ?? []);
  const axis = (unit, vertical) => ({
    type: 'value', scale: true, splitNumber: narrow ? 3 : 5, splitLine: { lineStyle: { color: css(ink.line) } }, axisLine: { show: false }, axisTick: { show: false }, axisLabel: { ...label, formatter: axisNumber(unit) },
    name: clean(unit?.name ?? ''), nameLocation: vertical ? 'end' : 'middle', nameGap: vertical ? 10 : 26, nameTextStyle: { ...label, fontWeight: 600, align: vertical ? 'left' : 'center' },
  });
  const many = data.series.length > 1;
  return {
    legend: legendOf(ink, many, data.series.map(x => x.name)), grid: { left: 4, right: 28, top: many ? 54 : 28, bottom: 22, containLabel: true }, xAxis: axis(data.units[0], false), yAxis: axis(data.units[1], true),
    series: data.series.map(one => ({
      name: one.name, type: 'scatter', cursor: 'pointer', data: one.values.map((v, i) => v == null || data.across[i] == null ? null : { value: [data.across[i], v], at: i, itemStyle: { opacity: chosen.size && !chosen.has(i) ? 0.25 : 0.82 } }).filter(x => x),
      symbolSize: (_, hit) => most ? 8 + 30 * Math.sqrt(sizes[hit.data.at] / most) : 11, itemStyle: { color: css(one.rest ? ink.rest : ink.series[(known.get(one.name) ?? 0) % 6]), borderColor: css(ink.ground), borderWidth: 1.5 },
      label: { show: !!data.marks, position: 'top', color: css(ink.text), fontFamily: ink.font, fontSize: 11, formatter: hit => data.labels[hit.data.at] }, labelLayout: { hideOverlap: true },
    })),
    tooltip: tip(ink, { trigger: 'item', formatter: hit => [`{h|${clean(data.labels[hit.data.at])}}`, ...data.hints[hit.data.at].split('\n').map(x => { const at = x.indexOf(': '); return line('', x.slice(0, at), x.slice(at + 2)); })].join('\n') }),
  };
}

/** Draws a place with data-chart, or draws it again. onPick gets what was clicked as points of the address, and its words. The colours of the names are kept in "colours". */
export function draw(place, onPick, colours = new Map()) {
  if (!window.echarts) { return; }
  let entry = drawn.get(place);
  if (!entry) {
    const chart = window.echarts.init(place, null, { renderer: 'canvas' });
    entry = { chart, data: null, slots: colours };
    entry.paint = () => { if (place.isConnected && place.clientWidth) { chart.setOption(options(entry.data, place), true); } };
    entry.watch = new ResizeObserver(() => { if (place.clientWidth) { chart.resize(); entry.paint(); } });
    chart.on('click', hit => {
      const at = hit.data?.at ?? hit.dataIndex, label = entry.data.points?.[at], more = entry.data.type === 'ring' ? null : entry.data.series[hit.seriesIndex]?.point;
      if (label != null && entry.pick) { entry.pick([label, ...(more ? [more] : [])], more ? `${entry.data.labels[at]}, ${entry.data.series[hit.seriesIndex].name}` : entry.data.labels[at], at); }
    });
    // beside the bars counts as well: the whole column of a label can be clicked
    chart.getZr().on('click', hit => {
      if (hit.target || !entry.pick || !entry.data.points || entry.data.type === 'ring' || entry.data.type === 'scatter') { return; }
      const spot = [hit.offsetX, hit.offsetY];
      if (!chart.containPixel({ gridIndex: 0 }, spot)) { return; }
      const at = chart.convertFromPixel({ gridIndex: 0 }, spot)[entry.data.lying ? 1 : 0];
      if (entry.data.points[at] != null) { entry.pick([entry.data.points[at]], entry.data.labels[at], at); }
    });
    drawn.set(place, entry);
  }
  entry.data = JSON.parse(place.dataset.chart);
  entry.pick = onPick;
  if (entry.data.lying) { place.style.minHeight = `${entry.data.labels.length * Math.max(22, entry.data.series.filter(x => !entry.data.stacked || x.before).length * 13 + 8) + 34}px`; }
  entry.paint();
  entry.watch.observe(place);
}

/** Marks the chosen labels without asking the server again. */
export function choose(place, points) {
  const entry = drawn.get(place);
  if (!entry) { return; }
  const labels = (entry.data.points ?? []).flatMap((x, i) => points.includes(x) ? [i] : []);
  entry.data.chosen = labels.length ? labels : null;
  entry.data.chosenPart = entry.data.series.find(x => x.point && points.includes(x.point))?.point;
  entry.paint();
}

/** Forgets the charts inside of something that goes away. */
export function free(root) {
  for (const [place, entry] of drawn) {
    if (root.contains(place)) { entry.watch.disconnect(); entry.chart.dispose(); drawn.delete(place); }
  }
}

function again() { inks = null; for (const entry of drawn.values()) { entry.paint(); } }
new MutationObserver(again).observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme', 'class'] });
window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', again);
