import assert from 'node:assert/strict';
import test from 'node:test';
import { every, written } from '../../src/MatBi.Web/wwwroot/js/axis.js';

const names = (count, step) => Array.from({ length: count }, (_, i) => i).filter(i => written(i, count, step));

test('the last month always has its name', () => {
  for (const room of [120, 180, 240, 300, 420, 900]) {
    for (const count of [1, 2, 7, 12, 13, 24, 31, 365]) {
      for (const ends of [true, false]) { assert.equal(names(count, every(count, room, 52, ends)).at(-1), count - 1); }
    }
  }
});

test('names do not touch each other, and none is left out without need', () => {
  for (const room of [120, 180, 240, 300, 420, 900]) {
    for (const count of [2, 7, 12, 24, 90]) {
      const step = every(count, room, 52, true), apart = room / (count - 1), at = names(count, step);
      if (at.length > 1) { assert.ok(room - 52 >= at.at(-2) * apart + 26, `${count} in ${room}`); }
    }
  }
  assert.equal(every(6, 900, 52, true), 1);
  assert.equal(every(12, 900, 52, false), 1);
});
