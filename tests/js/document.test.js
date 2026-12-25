import assert from 'node:assert/strict';
import { test } from 'node:test';
import * as doc from '../../src/MatBi.Web/wwwroot/js/editor/document.js';
import { History } from '../../src/MatBi.Web/wwwroot/js/editor/history.js';

const empty = { pages: [{ id: 'p1', name: '', tiles: [], phone: [] }], filters: [] };
const bar = { kind: 'Bar', w: 6, h: 7, measures: [1] };

test('tiles are added, copied and removed, and the document before stays as it was', () => {
  const one = doc.addTile(empty, 'p1', bar), two = doc.addTile(one.document, 'p1', bar), three = doc.duplicateTile(two.document, two.id);
  assert.deepEqual([one.id, two.id, three.id], ['t1', 't2', 't3']);
  assert.deepEqual(two.document.pages[0].tiles.map(tile => [tile.id, tile.x, tile.y]), [['t1', 0, 0], ['t2', 6, 0]]);
  assert.deepEqual(three.document.pages[0].tiles.map(tile => [tile.id, tile.x, tile.y]), [['t1', 0, 0], ['t2', 6, 0], ['t3', 6, 7]]);
  assert.equal(empty.pages[0].tiles.length, 0);
  assert.deepEqual(doc.tileOf(three.document, 't3').measures, [1]);
  assert.deepEqual(doc.removeTile(three.document, 't2').pages[0].tiles.map(tile => [tile.id, tile.y]), [['t1', 0], ['t3', 0]]);
  assert.equal(doc.freshId(doc.removeTile(three.document, 't2'), 't'), 't2');
});

test('there are limits', () => {
  let all = empty;
  for (let i = 0; i < 45; i++) { all = doc.addTile(all, 'p1', bar).document; }
  assert.equal(all.pages[0].tiles.length, doc.MostTiles);
  assert.equal(doc.addTile(all, 'p1', bar).id, null);
  for (let i = 0; i < 25; i++) { all = doc.addPage(all).document; all = doc.addFilter(all, { kind: 'List', column: 1 }).document; }
  assert.deepEqual([all.pages.length, all.filters.length], [doc.MostPages, doc.MostFilters]);
  assert.equal(doc.removePage(empty, 'p1'), empty);
});

test('the order for the phone is the one of reading until somebody changes it, and new tiles come last', () => {
  let all = doc.addTile(doc.addTile(empty, 'p1', bar).document, 'p1', bar).document;
  assert.deepEqual(doc.phoneOrder(all.pages[0]), ['t1', 't2']);
  all = doc.movePhone(all, 'p1', 't2', -1);
  assert.deepEqual(doc.phoneOrder(all.pages[0]), ['t2', 't1']);
  assert.deepEqual(doc.movePhone(all, 'p1', 't2', -1).pages[0].phone, ['t2', 't1']);
  all = doc.addTile(all, 'p1', bar, { x: 0, y: 0 }).document;
  assert.deepEqual(doc.phoneOrder(all.pages[0]), ['t2', 't1', 't3']);
  assert.deepEqual(doc.phoneOrder(doc.removeTile(all, 't2').pages[0]), ['t1', 't3']);
});

test('moving a tile asks for no new numbers, another measure does', () => {
  const all = doc.addTile(empty, 'p1', bar).document, tile = doc.tileOf(all, 't1');
  assert.equal(doc.question(all, { ...tile, x: 3, h: 9 }), doc.question(all, tile));
  assert.notEqual(doc.question(all, { ...tile, measures: [2] }), doc.question(all, tile));
  assert.notEqual(doc.question(doc.addFilter(all, { kind: 'List', column: 4 }).document, tile), doc.question(all, tile));
});

test('undo and redo go through the states, and typing is one step', () => {
  const past = new History('a');
  assert.deepEqual([past.canUndo, past.undo()], [false, null]);
  past.push('b');
  past.push('c', 'title', 1000);
  past.push('cd', 'title', 1300);
  past.push('cde', 'title', 1600);
  assert.equal(past.undo(), 'b');
  assert.equal(past.redo(), 'cde');
  past.push('cdef', 'title', 1700);
  assert.equal(past.undo(), 'cde'); // after going back a new step begins
  past.push('x');
  assert.deepEqual([past.canRedo, past.now], [false, 'x']);
  past.push('y', 'title', 5000);
  past.push('z', 'title', 9000);
  assert.equal(past.undo(), 'y');
});

test('the past has an end', () => {
  const past = new History(0, 3);
  for (let i = 1; i < 10; i++) { past.push(i); }
  assert.deepEqual([past.undo(), past.undo(), past.undo(), past.undo()], [8, 7, 6, null]);
});
