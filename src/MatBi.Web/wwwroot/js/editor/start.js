/* What a new tile shows at first, and what stays when a tile becomes another kind. No page in here. */

/** "12:Month" for a date with a step, "12" for any other column. */
export const keyOf = one => one.grain && one.grain !== 'None' ? `${one.column}:${one.grain}` : String(one.column);
export const dimensionOf = key => { const [column, grain] = key.split(':'); return { column: Number(column), grain: grain ?? 'None' }; };

const isDate = column => column.type === 'Date' || column.type === 'DateTime';

/** A tile of this kind with what fits best: the measure that was used last, a date for a line, a text for everything else. */
export function fresh(kind, catalog, page) {
  const shape = catalog.shapes[kind], tile = { kind, w: shape.w, h: shape.h };
  if (!shape.asks) { return tile; }
  const known = Object.keys(catalog.measures).map(Number), used = page.tiles.map(one => one.measures?.[0]).filter(one => known.includes(one));
  const measure = used.at(-1) ?? known[0];
  if (!measure) { return tile; }
  const others = known.filter(one => one !== measure), rows = shape.mostRows ? candidates(kind, measure, catalog, page) : [];
  tile.measures = [measure, ...others].slice(0, Math.max(1, shape.leastMeasures));
  if (kind === 'Combo' && others.length) { tile.lines = [others[0]]; }
  if (rows.length) { tile.rows = [dimensionOf(rows[0])]; }
  if (shape.leastSplit && rows.length > 1) { tile.cols = [dimensionOf(rows[1])]; }
  if (kind === 'Bar' && tile.rows?.[0].grain === 'None') { tile.lying = true; }
  return tile;
}

/** The columns a measure can be split by, the best first: those no other tile shows yet, from its own table. */
function candidates(kind, measure, catalog, page) {
  const table = catalog.measures[measure]?.table, all = Object.entries(catalog.columns).map(([id, column]) => ({ id, ...column }));
  const taken = new Set(page.tiles.filter(one => one.kind !== 'Table').flatMap(one => one.rows ?? []).map(one => String(one.column)));
  const fits = all.filter(one => table == null || one.table === table);
  const texts = fits.filter(one => one.type === 'Text').sort((a, b) => taken.has(a.id) - taken.has(b.id)).map(one => one.id);
  const days = fits.filter(isDate).map(one => `${one.id}:Month`);
  return kind === 'Line' || kind === 'Combo' ? [...days, ...texts] : kind === 'Heat' || kind === 'Pivot' ? [...texts.slice(0, 1), ...days, ...texts.slice(1)] : [...texts, ...days];
}

/** The same content as another kind of tile. What does not fit is left out, what fits elsewhere moves there. */
export function asKind(tile, kind, catalog) {
  const shape = catalog.shapes[kind], measures = [...tile.measures ?? [], ...tile.kind === 'Combo' && kind !== 'Combo' ? tile.lines ?? [] : []], by = [...tile.rows ?? [], ...tile.cols ?? []];
  const next = { ...tile, kind, measures, rows: by.slice(0, shape.mostRows), cols: [], w: Math.max(tile.w, shape.leastW), h: Math.max(tile.h, shape.leastH) };
  if (kind === 'Combo' && tile.kind !== 'Combo') { [next.measures, next.lines] = [measures.slice(0, 1), measures.slice(1, 5)]; }
  if (kind !== 'Combo') { delete next.lines; }
  if (shape.mostSplit && by.length > 1 && kind !== 'Pivot') { [next.rows, next.cols] = [by.slice(0, 1), by.slice(1, 2)]; }
  if (kind === 'Pivot' && by.length > 1) { [next.rows, next.cols] = tile.cols?.length ? [tile.rows.slice(0, 3), tile.cols] : [by.slice(0, 3), []]; }
  next.measures = next.measures.slice(0, next.cols.length && (kind === 'Bar' || kind === 'Line') ? 1 : shape.mostMeasures);
  if (!next.rows.length) { delete next.drill; }
  return next;
}
