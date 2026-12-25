/* Undo and redo: every state is a whole document, nothing is ever changed in place. */

/** What was typed into the same field in this time is one step. */
const Together = 900;

export class History {
  #past = [];
  #next = [];
  #now;
  #sign = null;
  #at = 0;
  #most;

  constructor(first, most = 100) { this.#now = first; this.#most = most; }

  get now() { return this.#now; }
  get canUndo() { return this.#past.length > 0; }
  get canRedo() { return this.#next.length > 0; }

  /** @param sign Names the field. Changes with the same sign shortly after each other are one step. */
  push(state, sign = null, time = Date.now()) {
    if (sign === null || sign !== this.#sign || time - this.#at > Together) {
      this.#past.push(this.#now);
      if (this.#past.length > this.#most) { this.#past.shift(); }
    }
    [this.#now, this.#next, this.#sign, this.#at] = [state, [], sign, time];
  }

  /** The same moment seen differently (another tile is chosen): no step of its own. */
  replace(state) { this.#now = state; }

  undo() { return this.#go(this.#past, this.#next); }
  redo() { return this.#go(this.#next, this.#past); }

  #go(from, to) {
    if (!from.length) { return null; }
    to.push(this.#now);
    this.#now = from.pop();
    this.#sign = null;
    return this.#now;
  }
}
