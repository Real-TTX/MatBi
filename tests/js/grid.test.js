import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { bottom, fit, gap, nudge, pack, place, touch } from '../../src/MatBi.Web/wwwroot/js/editor/grid.js';

const tile = ([id, x, y, w, h]) => ({ id, x, y, w, h });
const text = tiles => tiles.map(({ id, x, y, w, h }) => `${id} ${x},${y} ${w}x${h}`).join(' | ');
const page = (...tiles) => tiles.map(tile);

test('packs like the server', () => {
  for (const { in: before, out } of JSON.parse(readFileSync(new URL('layouts.json', import.meta.url))).cases) { assert.equal(text(pack(before.map(tile))), text(out.map(tile))); }
});

test('a tile takes the place where it is held, and what lies there goes below it', () => {
  const tiles = page(['a', 0, 0, 6, 4], ['b', 6, 0, 6, 4], ['c', 0, 4, 12, 4]);
  assert.equal(text(place(tiles, { ...tiles[2], y: 0 })), 'c 0,0 12x4 | a 0,4 6x4 | b 6,4 6x4');
  assert.equal(text(place(tiles, { ...tiles[0], y: 4 })), text(tiles)); // not half way over it yet
  assert.equal(text(place(tiles, { ...tiles[0], y: 7 })), 'b 6,0 6x4 | c 0,4 12x4 | a 0,8 6x4');
});

test('a wider tile pushes its neighbour down and never covers it', () => {
  const tiles = page(['a', 0, 0, 6, 4], ['b', 6, 0, 6, 4]);
  assert.equal(text(place(tiles, { ...tiles[0], w: 8 })), 'a 0,0 8x4 | b 6,4 6x4');
});

test('small tiles beside a high one stay above', () => {
  const tiles = page(['high', 0, 0, 6, 20], ['small', 6, 0, 6, 2], ['new', 0, 20, 12, 3]);
  assert.equal(text(place(tiles, { ...tiles[2], y: 5 })), 'small 6,0 6x2 | new 0,2 12x3 | high 0,5 6x20');
});

test('arrow keys go one column sideways, and up and down to where something changes', () => {
  const tiles = page(['a', 0, 0, 6, 4], ['b', 0, 4, 6, 6]);
  assert.equal(text(nudge(tiles, 'a', 1, 0)), 'a 1,0 6x4 | b 0,4 6x6');
  assert.equal(text(nudge(tiles, 'a', -1, 0)), text(tiles));
  assert.equal(text(nudge(tiles, 'a', 0, 1)), 'b 0,0 6x6 | a 0,6 6x4');
  assert.equal(text(nudge(nudge(tiles, 'a', 0, 1), 'a', 0, -1)), text(tiles));
  assert.equal(text(nudge(tiles, 'a', 0, -1)), text(tiles));
});

test('a new tile fills a gap, else stands at the end', () => {
  assert.deepEqual(gap([], 6, 7), { x: 0, y: 0 });
  assert.deepEqual(gap(page(['a', 0, 0, 3, 3]), 3, 3), { x: 3, y: 0 });
  assert.deepEqual(gap(page(['a', 0, 0, 6, 7]), 6, 7), { x: 6, y: 0 });
  assert.deepEqual(gap(page(['a', 0, 0, 3, 3], ['b', 3, 0, 9, 7]), 3, 4), { x: 0, y: 3 });
  assert.deepEqual(gap(page(['a', 0, 0, 12, 7]), 6, 7), { x: 0, y: 7 });
});

test('a tile keeps its least size and stays inside', () => {
  const { x, y, w, h } = fit({ x: 11, y: -3, w: 1, h: 99 }, { leastW: 3, leastH: 4 });
  assert.deepEqual([x, y, w, h], [9, 0, 3, 24]);
});

test('whatever happens, nothing covers anything and packing again changes nothing', () => {
  let seed = 7;
  const dice = most => { seed = seed * 1103515245 + 12345 & 0x7fffffff; return seed % most; };
  for (let round = 0; round < 300; round++) {
    let tiles = [];
    for (let i = 0; i < 9; i++) { tiles = place(tiles, fit({ id: `t${i}`, x: dice(12), y: dice(30), w: 1 + dice(8), h: 1 + dice(8) })); }
    const one = tiles[dice(9)];
    tiles = place(tiles, fit({ ...one, x: dice(12), y: dice(30), w: 1 + dice(12), h: 1 + dice(9) }));
    assert.equal(tiles.length, 9);
    assert.ok(tiles.every((a, i) => tiles.every((b, k) => i === k || !touch(a, b))), text(tiles));
    assert.equal(text(pack(tiles)), text(tiles));
    assert.ok(bottom(tiles) <= 200);
  }
});
