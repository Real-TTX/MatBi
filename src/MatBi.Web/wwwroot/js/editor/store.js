/* Talks to the server: saves the draft by itself, one saving after the other, and says in which state it is. */

const Pause = 700, Again = 5000;

export class Store {
  #address; #token; #revision; #tell; #conflict;
  #wanted = null;
  #stored;
  #running = null;
  #timer = 0;
  #stopped = false;

  /** @param tell Gets "saved", "saving", "waiting" (no network, it goes on trying) or "wrong" with a sentence. */
  constructor({ address, token, revision, document, tell, conflict }) {
    [this.#address, this.#token, this.#revision, this.#stored, this.#tell, this.#conflict] = [address, token, revision, document, tell, conflict];
  }

  get revision() { return this.#revision; }
  get isSaved() { return this.#wanted === null && !this.#running; }

  /** The answer as data, or a reason: { status, text?, place? }. 0 is no network. */
  async post(handler, fields, signal) {
    const body = new FormData();
    body.append('__RequestVerificationToken', this.#token);
    for (const [name, value] of Object.entries(fields)) { body.append(name, value); }
    try {
      const answer = await fetch(`${this.#address}?handler=${handler}`, { method: 'POST', body, signal, credentials: 'same-origin' });
      if (answer.redirected) { return { status: 0 }; } // signed out in between
      const kind = answer.headers.get('content-type') ?? '';
      return { status: answer.status, ...(kind.includes('json') ? await answer.json() : { html: await answer.text() }) };
    } catch (error) {
      if (signal?.aborted) { return { status: -1 }; }
      if (error instanceof TypeError) { return { status: 0 }; }
      throw error;
    }
  }

  later(document) {
    if (this.#stopped) { return; }
    this.#wanted = document === this.#stored ? null : document;
    if (this.#wanted === null && !this.#running) { window.clearTimeout(this.#timer); this.#tell('saved'); return; }
    this.#tell('saving');
    this.#in(Pause);
  }

  stop() { this.#stopped = true; this.#wanted = null; window.clearTimeout(this.#timer); }

  /** Saves what is still open now. True when the server has everything. */
  async flush() {
    window.clearTimeout(this.#timer);
    while (this.#running || this.#wanted !== null) {
      if (!await (this.#running ?? this.#save())) { return false; }
    }
    return true;
  }

  #in(time) {
    window.clearTimeout(this.#timer);
    this.#timer = window.setTimeout(() => { if (!this.#running) { this.#save(); } }, time);
  }

  #save() {
    if (this.#wanted === null) { return Promise.resolve(true); }
    const document = this.#wanted;
    this.#wanted = null;
    this.#running = this.#send(document).finally(() => {
      this.#running = null;
      if (this.#wanted !== null && !this.#stopped) { this.#in(this.#failed ? Again : Pause); }
    });
    return this.#running;
  }

  #failed = false;

  async #send(document) {
    const answer = await this.post('Save', { document: JSON.stringify(document), revision: this.#revision });
    this.#failed = answer.status !== 200;
    if (answer.status === 200) {
      [this.#revision, this.#stored] = [answer.revision, document];
      if (this.#wanted === null) { this.#tell('saved'); }
      return true;
    }
    if (answer.status === 409) { this.stop(); this.#conflict(document); return false; }
    if (answer.status === 400 && answer.text) { this.#tell('wrong', answer.text); return false; } // the next change is tried again
    this.#wanted ??= document;
    this.#tell('waiting');
    return false;
  }
}
