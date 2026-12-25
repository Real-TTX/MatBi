import assert from 'node:assert/strict';
import { test } from 'node:test';
import { asKind, dimensionOf, fresh, keyOf } from '../../src/MatBi.Web/wwwroot/js/editor/start.js';

const shape = (w, h, leastMeasures = 0, mostMeasures = 0, mostRows = 0, leastSplit = 0, mostSplit = 0) => ({ w, h, leastW: 2, leastH: 2, leastMeasures, mostMeasures, mostRows, leastSplit, mostSplit, asks: mostMeasures > 0 });
const catalog = {
  shapes: {
    Number: shape(3, 3, 1, 1), Bar: shape(6, 7, 1, 6, 1, 0, 1), Line: shape(6, 7, 1, 6, 1, 0, 1), Combo: shape(6, 7, 1, 4, 1), Ring: shape(4, 7, 1, 1, 1), Table: shape(6, 7, 0, 10, 4), Pivot: shape(6, 7, 1, 5, 3, 0, 1),
    Heat: shape(6, 7, 1, 1, 1, 1, 1), Scatter: shape(6, 7, 2, 3, 1, 0, 1), Text: shape(4, 3),
  },
  measures: { 1: { name: 'Umsatz', table: 7 }, 2: { name: 'Kosten', table: 7 } },
  columns: { 10: { type: 'Date', table: 7 }, 11: { type: 'Text', table: 7 }, 12: { type: 'Text', table: 7 }, 13: { type: 'Whole', table: 7 }, 14: { type: 'Text', table: 8 } },
};
const none = { tiles: [] };

test('a new tile shows something at once', () => {
  assert.deepEqual(fresh('Number', catalog, none), { kind: 'Number', w: 3, h: 3, measures: [1] });
  assert.deepEqual(fresh('Line', catalog, none).rows, [{ column: 10, grain: 'Month' }]);
  assert.deepEqual([fresh('Bar', catalog, none).rows, fresh('Bar', catalog, none).lying], [[{ column: 11, grain: 'None' }], true]);
  assert.deepEqual([fresh('Heat', catalog, none).rows, fresh('Heat', catalog, none).cols], [[{ column: 11, grain: 'None' }], [{ column: 10, grain: 'Month' }]]);
  assert.deepEqual(fresh('Scatter', catalog, none).measures, [1, 2]);
  assert.deepEqual([fresh('Combo', catalog, none).measures, fresh('Combo', catalog, none).lines], [[1], [2]]);
  assert.deepEqual(fresh('Text', catalog, none), { kind: 'Text', w: 4, h: 3 });
});

test('it takes the measure of before and a column that no other tile shows', () => {
  const page = { tiles: [{ kind: 'Ring', measures: [2], rows: [{ column: 11, grain: 'None' }] }, { kind: 'Number', measures: [999] }] };
  assert.deepEqual([fresh('Bar', catalog, page).measures, fresh('Bar', catalog, page).rows[0].column], [[2], 12]);
  assert.deepEqual(fresh('Bar', { ...catalog, measures: {} }, page), { kind: 'Bar', w: 6, h: 7 });
});

test('another kind keeps what fits', () => {
  const bar = { id: 't1', kind: 'Bar', x: 0, y: 0, w: 6, h: 7, measures: [1, 2], rows: [dimensionOf('10:Month')], cols: [] };
  const combo = asKind(bar, 'Combo', catalog);
  assert.deepEqual([combo.measures, combo.lines], [[1], [2]]);
  assert.deepEqual([asKind(combo, 'Bar', catalog).measures, asKind(combo, 'Bar', catalog).lines], [[1, 2], undefined]);
  const split = { ...bar, measures: [1], cols: [dimensionOf('11')] }, table = asKind(split, 'Table', catalog);
  assert.deepEqual([table.rows.map(keyOf), table.cols], [['10:Month', '11'], []]);
  assert.deepEqual([asKind(table, 'Line', catalog).rows.map(keyOf), asKind(table, 'Line', catalog).cols.map(keyOf)], [['10:Month'], ['11']]);
  assert.deepEqual(asKind(split, 'Pivot', catalog).cols.map(keyOf), ['11']);
  assert.deepEqual([asKind(split, 'Ring', catalog).rows.map(keyOf), asKind({ ...bar, w: 1 }, 'Ring', catalog).w, asKind(bar, 'Number', catalog).measures], [['10:Month'], 2, [1]]);
});
