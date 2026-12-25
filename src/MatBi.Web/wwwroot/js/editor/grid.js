/* The grid of a dashboard: twelve columns, and every tile falls up until it touches another one. The server does the same (DashboardRules.Pack), so what is stored is what was seen.
   No page in here, only numbers: tests/js runs it with "node --test". */
export const Columns = 12, MostHeight = 24;

const across = (a, b) => a.x < b.x + b.w && b.x < a.x + a.w;
export const touch = (a, b) => across(a, b) && a.y < b.y + b.h && b.y < a.y + a.h;

/** As people read: from top to bottom, then from left to right. */
export const inOrder = tiles => [...tiles].sort((a, b) => a.y - b.y || a.x - b.x);

export const bottom = tiles => tiles.reduce((most, tile) => Math.max(most, tile.y + tile.h), 0);

const at = (tile, y) => tile.y === y ? tile : { ...tile, y };

/** Moves every tile up as far as it goes; what would lie on another one goes below it. */
export function pack(tiles) {
  const placed = [];
  for (const tile of inOrder(tiles)) {
    let y = tile.y;
    const hits = to => placed.some(other => touch(other, { ...tile, y: to }));
    while (y > 0 && !hits(y - 1)) { y--; }
    while (hits(y)) { y++; }
    placed.push(at(tile, y));
  }
  return inOrder(placed);
}

/** One after the other, each on top of what lies there already. */
function stack(tiles) {
  const placed = [];
  for (const tile of tiles) { placed.push(at(tile, bottom(placed.filter(other => across(other, tile))))); }
  return placed;
}

export function fit(tile, least = { leastW: 1, leastH: 1 }) {
  const w = Math.min(Columns, Math.max(least.leastW, Math.round(tile.w))), h = Math.min(MostHeight, Math.max(least.leastH, Math.round(tile.h)));
  return { ...tile, w, h, x: Math.min(Columns - w, Math.max(0, Math.round(tile.x))), y: Math.max(0, Math.round(tile.y)) };
}

/** Puts a tile, new or moved or of another size, where somebody holds it. Whatever it covers by more than half its height, and what rests on that, makes way downwards. */
export function place(tiles, moved) {
  const others = stack(inOrder(tiles.filter(tile => tile.id !== moved.id)));
  const away = others.filter(tile => across(tile, moved) && tile.y + tile.h / 2 > moved.y);
  for (let i = 0; i < away.length; i++) {
    for (const tile of others) { if (!away.includes(tile) && tile.y > away[i].y && across(tile, away[i])) { away.push(tile); } }
  }
  return inOrder(stack([...others.filter(tile => !away.includes(tile)), moved, ...others.filter(tile => away.includes(tile))]));
}

const same = (a, b) => a.length === b.length && a.every((tile, i) => tile.id === b[i].id && tile.x === b[i].x && tile.y === b[i].y && tile.w === b[i].w && tile.h === b[i].h);

/** One step with an arrow key: sideways by a column, up and down to the next place where something changes. */
export function nudge(tiles, id, dx, dy) {
  const now = inOrder(tiles), tile = now.find(one => one.id === id);
  if (!tile) { return now; }
  if (dx) { return place(now, fit({ ...tile, x: tile.x + dx })); }
  for (let y = tile.y + dy; y >= 0 && y <= bottom(now); y += dy) {
    const next = place(now, { ...tile, y });
    if (!same(next, now)) { return next; }
  }
  return now;
}

/** The first gap that is large enough, else the end of the page. */
export function gap(tiles, w, h) {
  const end = bottom(tiles);
  for (let y = 0; y < end; y++) {
    for (let x = 0; x + w <= Columns; x++) {
      if (!tiles.some(tile => touch(tile, { x, y, w, h })) && y + h <= end) { return { x, y }; }
    }
  }
  // beside the last ones, when there is room in their row
  const last = tiles.filter(tile => tile.y + tile.h === end);
  for (let x = 0; last.length && x + w <= Columns; x++) {
    const y = bottom(tiles.filter(tile => across(tile, { x, w })));
    if (y < end) { return { x, y }; }
  }
  return { x: 0, y: end };
}
