/* What stands beside the canvas: the settings of the chosen tile, of a filter, or of the page. The fields come finished from the server (Edit.cshtml); here they are filled and read. */
import { phoneOrder } from './document.js';
import { asKind, dimensionOf, keyOf } from './start.js';

const Between = '␟', Nothing = '␀';
const icon = name => `<svg class="mat-icon" aria-hidden="true"><use href="#mat-i-${name}"></use></svg>`;
const fill = (text, ...values) => text.replace(/\{(\d)\}/g, (_, i) => values[i] ?? '');
const isDate = type => type === 'Date' || type === 'DateTime';
const isNumber = type => type === 'Whole' || type === 'Decimal';

export class Panel {
  #root; #data; #hooks;
  #forms = {};
  #now = null;
  #filling = false;
  #names = new Map(); // what the values of a list are called, by column and value
  #own = null;
  #start = null;

  /** @param hooks tile(change, sign), kind(tile), filter(change, sign), page(change, sign), addFilter(column), phone(id, step), choose(id), measure(choice). */
  constructor(root, data, address, hooks) {
    [this.#root, this.#data, this.address, this.#hooks] = [root, data, address, hooks];
    for (const form of root.querySelectorAll('[data-form]')) {
      this.#forms[form.dataset.form] = form;
      form.addEventListener('submit', event => event.preventDefault());
      for (const kind of ['input', 'change']) { form.addEventListener(kind, event => { if (!this.#filling) { this.#read(form.dataset.form, event.target, kind); } }); }
    }
    root.addEventListener('click', event => this.#click(event));
  }

  /** @param now { board, page, tile, filter }: the document, and what is chosen in it. */
  show(now) {
    this.#now = now;
    const which = now.tile ? 'tile' : now.filter ? 'filter' : 'page';
    for (const [name, form] of Object.entries(this.#forms)) { form.hidden = name !== which; }
    this.#filling = true;
    try { this[`_${which}`](now[which]); } finally { this.#filling = false; }
  }

  focus() { [...this.#root.querySelectorAll('[data-form]:not([hidden]) :is(input.mat-input, textarea, .mat-picker__trigger, [role=radio][aria-checked=true])')].find(one => one.offsetParent)?.focus(); }

  openFilters() { this.#forms.page.querySelector('[name=newFilter]').closest('.mat-picker').querySelector('.mat-picker__trigger').click(); }

  // ---- filling

  #field(name, form = this.#forms.tile) { return form.querySelector(`[name="${name}"]:not([type=hidden])`); }

  #set(name, value, form) {
    const field = this.#field(name, form), picker = field?.closest('.mat-picker');
    if (!field) { return; }
    if (picker) { if (field.value !== value) { window.MatUi.picker.set(picker, value); } }
    else if (field.type === 'checkbox') { field.checked = value; }
    else if (field !== document.activeElement && field.value !== value) { field.value = value; }
  }

  #when(scope, facts) { for (const part of scope.querySelectorAll('[data-when]')) { if (part.dataset.when in facts) { part.hidden = !facts[part.dataset.when]; } } }

  _tile(tile) {
    const form = this.#forms.tile, { shapes, kinds, texts, rows, cols } = this.#data, { kind } = tile, shape = shapes[kind];
    const measures = tile.measures ?? [], lines = tile.lines ?? [], split = tile.cols ?? [], by = tile.rows ?? [], many = measures.length > 1 || split.length > 0;
    form.querySelector('[data-tile-kind]').textContent = kinds[kind];
    for (const button of form.querySelectorAll('[data-kind]')) {
      const on = button.dataset.kind === kind;
      button.setAttribute('aria-checked', String(on));
      button.tabIndex = on ? 0 : -1;
    }
    this.#when(form, {
      asks: shape.asks, text: kind === 'Text', image: kind === 'Image', lines: kind === 'Combo', rows: shape.mostRows > 0, cols: shape.mostSplit > 0, gauge: kind === 'Gauge', number: kind === 'Number', bar: kind === 'Bar', line: kind === 'Line',
      days: tile.period?.kind === 'Between', periodColumn: Boolean(tile.period), compares: shape.compares, wanted: kind === 'Gauge' || kind === 'Number' && (tile.compare ?? 'None') !== 'None',
      stacks: many && (kind === 'Bar' || kind === 'Line' || kind === 'Combo'), marks: shape.asks && !['Number', 'Table', 'Pivot', 'Gauge'].includes(kind), totals: kind === 'Table' || kind === 'Pivot',
      more: shape.sorts || shape.limits || shape.drills, sorts: shape.sorts && by.length > 0, limits: shape.limits, drills: shape.drills && by.length > 0, rest: tile.top > 0,
    });
    this.#set('title', tile.title ?? '');
    this.#field('title').placeholder = shape.asks ? texts.automatic : texts.none;
    if (!shape.asks) {
      this.#set('text', tile.text ?? '');
      this.#set('alt', tile.alt ?? '');
      this.#set('cover', tile.cover === true);
      return;
    }

    const known = Object.fromEntries(Object.entries(this.#data.measures).map(([id, one]) => [id, one.name]));
    this.#well('measures', measures.map(String), split.length && (kind === 'Bar' || kind === 'Line') ? 1 : shape.mostMeasures, known, shape.mostMeasures > 1 ? texts.measures : texts.one, texts.measure, kind === 'Scatter' ? texts.roles : []);
    this.#well('lines', lines.map(String), 4, known, null, texts.measure);
    this.#well('rows', by.map(keyOf), shape.mostRows, this.#data.dimensions, rows[kind], texts.dimension);
    this.#well('cols', split.map(keyOf), 1, this.#data.dimensions, cols[kind], texts.dimension);
    this.#well('drill', (tile.drill ?? []).map(keyOf), 4, this.#data.dimensions, null, texts.dimension);
    this.#set('target', tile.target == null ? '' : String(tile.target));
    this.#set('targetMeasure', String(tile.targetMeasure ?? ''));
    this.#set('period', tile.period?.kind ?? '');
    this.#set('days', tile.period?.kind === 'Between' ? `${tile.period.from ?? ''}..${tile.period.to ?? ''}` : '');
    this.#set('periodColumn', String(tile.period?.column ?? ''));
    this.#set('compare', tile.compare ?? 'None');
    this.#set('trend', tile.trend ? keyOf(tile.trend) : '');
    this.#set('wanted', tile.wanted ?? 'None');
    this.#set('top', String(tile.top ?? 0));
    for (const name of ['lying', 'stacked', 'area', 'labels']) { this.#set(name, tile[name] === true); }
    this.#set('totals', tile.noTotals !== true);
    this.#set('rest', tile.noRest !== true);
    this.#sorts(tile, known);
    this.#owns(tile);
  }

  /** A field that takes one or several measures or columns. Several stand above it in their order. */
  #well(name, items, most, names, label, placeholder, roles = []) {
    const well = this.#forms.tile.querySelector(`[data-well="${name}"]`), picker = well.querySelector('.mat-picker'), input = picker.querySelector('.mat-picker__input');
    if (label) { well.querySelector('.mat-label').textContent = label; }
    let list = well.querySelector('.bi-well__list');
    if (!list) { list = Object.assign(document.createElement('ol'), { className: 'bi-well__list' }); picker.before(list); }
    const single = most === 1;
    Object.assign(well.dataset, { single: single ? 'yes' : 'no', most });
    picker.dataset.placeholder = !single && items.length ? this.#data.texts.another : placeholder;
    list.hidden = single || !items.length;
    list.replaceChildren(...single ? [] : items.map((item, index) => this.#line(names[item] ?? this.#data.texts.missing, index, items.length, roles[index])));
    picker.hidden = !single && items.length >= most;
    const value = single && names[items[0]] ? items[0] : '';
    if (input.value !== value) { window.MatUi.picker.set(picker, value); } else { this.#redraw(picker); }
  }

  /** The closed field again, after its placeholder or its options changed. */
  #redraw(picker) { const input = picker.querySelector('.mat-picker__input'), value = input.value; if (!value) { window.MatUi.picker.set(picker, ' '); window.MatUi.picker.set(picker, ''); } }

  #line(name, index, count, role = null) {
    const line = document.createElement('li'), text = document.createElement('span'), { texts } = this.#data;
    text.className = 'bi-well__name';
    text.textContent = name;
    if (role) { text.prepend(Object.assign(document.createElement('small'), { textContent: role })); }
    line.append(text);
    const add = (what, symbol, label, off) => {
      const button = document.createElement('button');
      [button.type, button.className, button.innerHTML, button.disabled] = ['button', 'mat-btn mat-btn--ghost mat-btn--icon mat-btn--sm', icon(symbol), off];
      button.setAttribute('aria-label', fill(label, name));
      button.dataset[what] = index;
      line.append(button);
    };
    if (count > 1) { add('up', 'chevron-up', texts.up, index === 0); }
    add('take', 'x', texts.take, false);
    return line;
  }

  #sorts(tile, known) {
    const place = this.#forms.tile.querySelector('[data-sort]'), { texts, columns } = this.#data;
    const by = [...[...tile.measures ?? [], ...tile.lines ?? []].map(id => [`m${id}`, known[id]]), ...(tile.rows ?? []).map(one => [`c${one.column}`, columns[one.column]?.name])].filter(([, name]) => name);
    const sign = JSON.stringify(by);
    if (place.dataset.sort !== sign) {
      place.dataset.sort = sign;
      place.replaceChildren(this.#template('sort'));
      const options = place.querySelector('.mat-picker__options');
      const choices = [['', texts.automatic], ...by.flatMap(([key, name]) => [[`${key}:d`, fill(texts.descending, name)], [`${key}:a`, fill(texts.ascending, name)]])];
      options.append(...choices.map(([value, name]) => this.#option(value, name)));
      window.MatUi.refresh(place);
    }
    this.#set('sort', tile.sort ? `${tile.sort.by}:${tile.sort.descending ? 'd' : 'a'}` : '');
  }

  #template(name) { return document.querySelector(`[data-template="${name}"]`).content.cloneNode(true); }

  #option(value, name) {
    const button = Object.assign(document.createElement('button'), { type: 'button', className: 'mat-picker__option' });
    button.dataset.value = value;
    button.append(Object.assign(document.createElement('span'), { className: 'mat-picker__text' }));
    button.firstChild.append(Object.assign(document.createElement('span'), { className: 'mat-picker__name', textContent: name }));
    return button;
  }

  /** A list whose values come from a column. */
  #values(field, column, values) {
    const picker = field.closest('.mat-picker');
    picker.dataset.sourceUrl = `${this.address}?handler=Values&column=${column}`;
    picker.querySelector('.mat-picker__options').append(...values.map(value => this.#option(value || Nothing, this.#names.get(`${column} ${value}`) ?? (value || this.#data.texts.empty))));
    field.value = values.map(value => value || Nothing).join(Between);
  }

  #chosen(field, column) {
    for (const option of field.closest('.mat-picker').querySelectorAll('.mat-picker__option')) { this.#names.set(`${column} ${option.dataset.value === Nothing ? '' : option.dataset.value}`, option.querySelector('.mat-picker__name').textContent); }
    return field.value ? field.value.split(Between).map(value => value === Nothing ? '' : value) : [];
  }

  // ---- what holds only in this tile

  #owns(tile) {
    const list = this.#forms.tile.querySelector('[data-own-list]'), filters = tile.filters ?? [], sign = `${tile.id} ${JSON.stringify(filters)}`, count = this.#forms.tile.querySelector('[data-own-count]');
    [count.hidden, count.textContent] = [!filters.length, filters.length];
    if (this.#own === sign) { return; }
    if (this.#own?.split(' ')[0] !== tile.id) { this.#forms.tile.querySelector('[data-own-filters]').open = filters.length > 0; }
    this.#own = sign;
    list.replaceChildren();
    for (const filter of filters) { this.#ownRow(list, filter); }
  }

  #ownRow(list, filter) {
    const row = this.#template('own').firstElementChild, type = this.#data.columns[filter?.column]?.type, kind = filter?.kind ?? 'In', id = `own${Date.now()}${list.childElementCount}`;
    for (const part of row.querySelectorAll('[id]')) { part.id = `${id}-${part.id}`; }
    for (const part of row.querySelectorAll('[for], [aria-describedby]')) { for (const name of ['for', 'aria-describedby']) { if (part.hasAttribute(name)) { part.setAttribute(name, part.getAttribute(name).split(' ').map(x => `${id}-${x}`).join(' ')); } } }
    const field = name => row.querySelector(`[name="${name}"]`), values = filter?.values ?? [];
    [field('ownColumn').value, field('ownKind').value] = [filter?.column ?? '', kind];
    const list1 = kind === 'In' || kind === 'NotIn', number = isNumber(type), day = isDate(type), limit = kind === 'AtLeast' || kind === 'AtMost';
    const which = !type || kind === 'Empty' || kind === 'Filled' ? null : list1 ? 'ownList' : limit && number ? 'ownNumber' : limit && day ? 'ownDay' : 'ownText';
    this.#when(row, Object.fromEntries(['ownList', 'ownText', 'ownNumber', 'ownDay'].map(name => [name, name === which])));
    if (type) { this.#values(field('ownList'), filter.column, which === 'ownList' ? values : []); }
    if (which && which !== 'ownList') { field(which).value = values[0] ?? ''; }
    list.append(row);
    window.MatUi.refresh(row);
    return row;
  }

  #readOwn(target) {
    const rows = [...this.#forms.tile.querySelectorAll('.bi-own')], tile = this.#now.tile, before = tile.filters ?? [];
    const filters = rows.map((row, index) => {
      const field = name => row.querySelector(`[name="${name}"]`), column = Number(field('ownColumn').value), old = before[index];
      if (!column) { return null; }
      const kind = field('ownKind').value || 'In', part = [...row.querySelectorAll('[data-when]')].find(one => !one.hidden)?.dataset.when;
      if (target.name === 'ownColumn' && row.contains(target)) { return { column, kind: 'In', values: [] }; }
      if (target.name === 'ownKind' && row.contains(target) && ['In', 'NotIn'].includes(kind) !== ['In', 'NotIn'].includes(old?.kind)) { return { column, kind, values: [] }; }
      const values = part === 'ownList' ? this.#chosen(field('ownList'), column) : part && field(part).value.trim() ? [field(part).value.trim()] : [];
      return { column, kind, values };
    });
    const found = filters.filter(Boolean);
    if (target.name?.startsWith('own') && !['ownColumn', 'ownKind'].includes(target.name)) { this.#own = `${tile.id} ${JSON.stringify(found)}`; } // the fields stand there already
    this.#hooks.tile({ filters: found }, `own ${target.name}`);
  }

  // ---- filter and page

  _filter(filter) {
    const form = this.#forms.filter, column = this.#data.columns[filter.column], { board } = this.#now, at = board.filters.indexOf(filter);
    this.#set('column', String(filter.column), form);
    this.#set('label', filter.label ?? '', form);
    this.#when(form, { numeric: isNumber(column?.type) });
    this.#set('control', filter.kind, form);
    form.querySelector('[data-do="filter-left"]').disabled = at === 0;
    form.querySelector('[data-do="filter-right"]').disabled = at === board.filters.length - 1;
    const place = form.querySelector('[data-start-value]'), sign = `${filter.id} ${filter.kind} ${filter.column}`, value = JSON.stringify(filter.start ?? []);
    if (this.#start?.sign === sign && this.#start.value === value) { return; }
    this.#start = { sign, value };
    place.replaceChildren(this.#template(filter.kind));
    const field = name => place.querySelector(`[name="${name}"]`), first = filter.start?.[0] ?? '', [from = '', to = ''] = first.includes('..') ? first.split('..') : [];
    if (filter.kind === 'Period') { [field('start').value, field('startDays').value] = first.includes('..') ? ['Between', first] : [first, '']; this.#when(place, { between: first.includes('..') }); }
    if (filter.kind === 'Range') { [field('startFrom').value, field('startTo').value] = [from, to]; }
    if (filter.kind === 'List') { this.#values(field('start'), filter.column, filter.start ?? []); }
    window.MatUi.refresh(place);
  }

  #readStart(target) {
    const { filter } = this.#now, place = this.#forms.filter.querySelector('[data-start-value]'), field = name => place.querySelector(`[name="${name}"]`);
    let start = [];
    if (filter.kind === 'List') { start = this.#chosen(field('start'), filter.column); }
    if (filter.kind === 'Range') { start = field('startFrom').value || field('startTo').value ? [`${field('startFrom').value}..${field('startTo').value}`] : []; }
    if (filter.kind === 'Period') {
      const free = field('start').value === 'Between';
      this.#when(place, { between: free });
      start = free ? field('startDays').value ? [field('startDays').value] : [] : field('start').value ? [field('start').value] : [];
      if (free && !start.length) { if (target.name === 'start') { window.setTimeout(() => place.querySelector('[data-picker=daterange] .mat-picker__trigger')?.click(), 60); } return; }
    }
    this.#start.value = JSON.stringify(start);
    this.#hooks.filter({ start }, target.name);
  }

  _page(page) {
    const form = this.#forms.page, { board } = this.#now, at = board.pages.indexOf(page), order = phoneOrder(page), list = form.querySelector('[data-phone-list]');
    this.#set('name', page.name ?? '', form);
    this.#field('name', form).placeholder = fill(this.#data.texts.page, at + 1);
    this.#set('newFilter', '', form);
    for (const [name, off] of [['page-left', at === 0], ['page-right', at === board.pages.length - 1], ['page-remove', board.pages.length < 2]]) { const button = form.querySelector(`[data-do="${name}"]`); [button.disabled, button.hidden] = [off, board.pages.length < 2]; }
    form.querySelector('[data-phone]').hidden = page.tiles.length < 2;
    form.querySelector('[data-do="phone-reset"]').hidden = !page.phone?.length;
    list.replaceChildren(...order.map((id, index) => {
      const tile = page.tiles.find(one => one.id === id), name = this.#hooks.name(tile), line = document.createElement('li'), text = document.createElement('span');
      [text.className, text.textContent] = ['bi-well__name', name];
      line.append(text);
      for (const [step, symbol, label] of [[-1, 'chevron-up', this.#data.texts.up], [1, 'chevron-down', this.#data.texts.down]]) {
        const button = Object.assign(document.createElement('button'), { type: 'button', className: 'mat-btn mat-btn--ghost mat-btn--icon mat-btn--sm', innerHTML: icon(symbol), disabled: step < 0 ? index === 0 : index === order.length - 1 });
        button.setAttribute('aria-label', fill(label, name));
        Object.assign(button.dataset, { phone: id, step });
        line.append(button);
      }
      return line;
    }));
  }

  // ---- reading

  #read(which, target, event) {
    const { name } = target;
    if (!name) { return; }
    const typed = target.matches('input.mat-input, textarea');
    if (event === 'input' !== typed) { return; } // pickers and switches say "change", text says "input"
    if (which === 'page') {
      if (name === 'name') { this.#hooks.page({ name: target.value }, 'name'); }
      if (name === 'newFilter' && target.value) { this.#hooks.addFilter(Number(target.value)); }
      return;
    }
    if (which === 'filter') {
      if (name === 'label') { this.#hooks.filter({ label: target.value || null }, 'label'); }
      else if (name === 'column') { this.#hooks.filter({ column: Number(target.value), kind: this.kindOf(target.value), start: [] }); }
      else if (name === 'control') { this.#hooks.filter({ kind: target.value, start: [] }); }
      else { this.#readStart(target); }
      return;
    }
    if (name.startsWith('own')) { this.#readOwn(target); return; }
    this.#readTile(name, target);
  }

  async #readTile(name, target) {
    const { tile } = this.#now, { value } = target;
    const well = target.closest('[data-well]');
    if (well) {
      const single = well.dataset.single === 'yes', old = tile[name] ?? [];
      if (!value && !single || value === ' ') { return; }
      let item = value;
      if (value.includes(':') && (name === 'measures' || name === 'lines')) {
        item = await this.#hooks.measure(value);
        if (!item) { this.show(this.#now); return; }
      }
      const one = !item ? null : name === 'measures' || name === 'lines' ? Number(item) : dimensionOf(item);
      const next = one === null ? [] : single ? [one] : old.some(x => JSON.stringify(x) === JSON.stringify(one)) ? old : [...old, one];
      const change = { [name]: next };
      if (name === 'cols' && next.length && !old.length && tile.kind === 'Bar') { change.stacked = true; }
      if (name === 'rows' && tile.kind === 'Bar' && !old.length) { change.lying = next[0].grain === 'None'; }
      if (name === 'rows' && single && old.length && tile.kind === 'Bar' && old[0].grain === 'None' && tile.lying && next[0]?.grain !== 'None') { change.lying = false; } // time runs from left to right
      this.#hooks.tile(change);
      return;
    }
    switch (name) {
      case 'title': case 'text': case 'alt': this.#hooks.tile({ [name]: value || null }, name); return;
      case 'cover': case 'lying': case 'stacked': case 'area': case 'labels': this.#hooks.tile({ [name]: target.checked }); return;
      case 'totals': this.#hooks.tile({ noTotals: !target.checked }); return;
      case 'rest': this.#hooks.tile({ noRest: !target.checked }); return;
      case 'top': this.#hooks.tile({ top: Number(value) }); return;
      case 'compare': case 'wanted': this.#hooks.tile({ [name]: value }); return;
      case 'target': this.#hooks.tile({ target: value === '' || Number.isNaN(Number(value)) ? null : Number(value) }, name); return;
      case 'targetMeasure': this.#hooks.tile({ targetMeasure: value.includes(':') ? await this.#hooks.measure(value) : value ? Number(value) : null }); return;
      case 'trend': this.#hooks.tile({ trend: value ? dimensionOf(value) : null }); return;
      case 'sort': { const [by, way] = value.split(':'); this.#hooks.tile({ sort: by ? { by, descending: way === 'd' } : null }); return; }
      case 'period': {
        const column = tile.period?.column ?? this.#day(tile);
        if (value && !column) { return; }
        this.#hooks.tile({ period: value ? { column, kind: value } : null });
        if (value === 'Between') { window.setTimeout(() => this.#field('days').closest('.mat-picker').querySelector('.mat-picker__trigger')?.click(), 60); }
        return;
      }
      case 'days': { const [from, to] = value.split('..'); this.#hooks.tile({ period: { ...tile.period, from: from || null, to: to || null } }); return; }
      case 'periodColumn': this.#hooks.tile({ period: { ...tile.period, column: Number(value) } }); return;
      default:
    }
  }

  /** The date a period goes by when nobody has said: the one on the axis, the one of a filter, the one of the table. */
  #day(tile) {
    const { columns, measures } = this.#data, date = id => columns[id] && isDate(columns[id].type);
    const table = measures[tile.measures?.[0]]?.table, all = Object.keys(columns).filter(date);
    return Number([...(tile.rows ?? []).map(one => one.column), tile.trend?.column, ...this.#now.board.filters.filter(one => one.kind === 'Period').map(one => one.column)].find(date) ?? all.find(id => columns[id].table === table) ?? all[0]) || null;
  }

  kindOf(column) { const type = this.#data.columns[column]?.type; return isDate(type) ? 'Period' : isNumber(type) ? 'Range' : 'List'; }

  /** A measure that was made just now is offered everywhere. */
  learn(choice, measure) {
    this.#data.measures[measure.id] = { name: measure.name, table: measure.table };
    this.#filling = true;
    for (const input of this.#root.querySelectorAll('[name=measures], [name=lines], [name=targetMeasure]')) {
      const picker = input.closest('.mat-picker');
      window.MatUi.picker.addOption(picker, { value: String(measure.id), name: measure.name });
      picker.querySelector(`.mat-picker__option[data-value="${choice}"]`)?.remove();
    }
    this.#filling = false;
  }

  #click(event) {
    const button = event.target.closest('button');
    if (!button) { return; }
    const { dataset } = button, well = button.closest('[data-well]')?.dataset.well, { tile } = this.#now;
    if (dataset.kind && dataset.kind !== tile.kind) { this.#hooks.kind(asKind(tile, dataset.kind, this.#data)); this.#forms.tile.querySelector(`[data-kind="${dataset.kind}"]`).focus(); }
    if (well && 'take' in dataset) { this.#hooks.tile({ [well]: tile[well].filter((_, i) => i !== Number(dataset.take)) }); this.#forms.tile.querySelector(`[data-well="${well}"] .mat-picker__trigger`)?.focus(); }
    if (well && 'up' in dataset) {
      const next = [...tile[well]], at = Number(dataset.up);
      [next[at - 1], next[at]] = [next[at], next[at - 1]];
      this.#hooks.tile({ [well]: next });
      this.#forms.tile.querySelector(`[data-well="${well}"] [data-up="${Math.max(1, at - 1)}"]`)?.focus();
    }
    if (dataset.phone) {
      this.#hooks.phone(dataset.phone, Number(dataset.step));
      const again = this.#forms.page.querySelector(`[data-phone="${dataset.phone}"][data-step="${dataset.step}"]`);
      (again?.disabled ? this.#forms.page.querySelector(`[data-phone="${dataset.phone}"]:not(:disabled)`) : again)?.focus();
    }
    if (dataset.do === 'phone-reset') { this.#hooks.page({ phone: [] }); }
    if (dataset.do === 'own-add') { const row = this.#ownRow(this.#forms.tile.querySelector('[data-own-list]'), null); row.querySelector('.mat-picker__trigger')?.focus(); }
    if (dataset.do === 'own-remove') { button.closest('.bi-own').remove(); this.#own = null; this.#readOwn(button); }
  }
}
