/**
 * The page's side of the solver worker: one worker for the app, started once, and a promise per
 * call.
 *
 * Nothing waits for it. Until the runtime has loaded `ready` is false and every caller asks the
 * server instead (see `solver.ts`), so the first puzzle of a visit is never held up by a download;
 * once it is true, solving happens on this device. A runtime that fails to load leaves it false for
 * good, and the server goes on answering — the endpoints are the builder's anyway.
 */

/** The methods `src/Wasm/Exports.cs` exports. */
export type EngineOp = 'Solve' | 'CountSolutions' | 'Candidates' | 'Hint' | 'Analyze';

export interface Engine {
  /** Whether a call would be answered here rather than waiting for the runtime. */
  readonly ready: boolean;
  /** Calls one exported method. Rejects with the engine's message when it throws. */
  call(op: EngineOp, ...args: (string | number)[]): Promise<string>;
}

/** An engine in a worker of its own, which can be thrown away with whatever it is in the middle of. */
export interface StoppableEngine extends Engine {
  /** Ends the worker. A call still in flight rejects; nothing after it is answered. */
  stop(): void;
}

type Reply =
  | { type: 'ready' }
  | { type: 'failed'; error: string }
  | { type: 'result'; id: number; result?: unknown; error?: string };

class WorkerEngine implements StoppableEngine {
  ready = false;
  private failed = false;
  private next = 0;
  private readonly pending = new Map<number, { resolve: (value: string) => void; reject: (error: Error) => void }>();
  private readonly worker: Worker;

  constructor() {
    // public/solver-worker.js, served as it is — see the comment at its top for why it is not bundled
    this.worker = new Worker(`${import.meta.env.BASE_URL}solver-worker.js`, { type: 'module' });

    this.worker.onmessage = (event: MessageEvent<Reply>) => {
      const reply = event.data;

      if (reply.type === 'ready') {
        this.ready = !this.failed;
      } else if (reply.type === 'failed') {
        this.fail(reply.error);
      } else {
        const waiting = this.pending.get(reply.id);
        this.pending.delete(reply.id);
        if (reply.error !== undefined) waiting?.reject(new Error(reply.error));
        else waiting?.resolve(String(reply.result));
      }
    };

    // a worker that dies takes every call in flight with it, and nothing after it would be answered
    this.worker.onerror = (event) => this.fail(event.message || 'The solver stopped.');
  }

  call(op: EngineOp, ...args: (string | number)[]): Promise<string> {
    if (this.failed) return Promise.reject(new Error('The solver is not available.'));

    const id = this.next++;
    return new Promise((resolve, reject) => {
      this.pending.set(id, { resolve, reject });
      this.worker.postMessage({ id, op, args });
    });
  }

  stop() {
    this.worker.terminate();
    this.failed = true;
    this.ready = false;
    for (const waiting of this.pending.values()) waiting.reject(new Error('Stopped.'));
    this.pending.clear();
  }

  private fail(error: string) {
    if (!this.failed) console.warn(`Solving on the server: the solver in this browser did not start (${error}).`);

    this.failed = true;
    this.ready = false;
    for (const waiting of this.pending.values()) waiting.reject(new Error(error));
    this.pending.clear();
  }
}

let started: Engine | null = null;

/**
 * The app's engine, started the first time this is asked. Null where there is nothing to start it
 * in — no `Worker`, which is the test environment as well as a very old browser.
 */
export function startEngine(): Engine | null {
  if (started) return started;
  if (typeof Worker === 'undefined') return null;

  try {
    started = new WorkerEngine();
  } catch (error) {
    console.warn('Solving on the server: the solver could not be started.', error);
    return null;
  }

  return started;
}

/**
 * An engine of its own, for a call long enough to hold up everything queued behind it on the app's
 * one: a full human solve, which on a cross is tens of seconds in a browser. A worker answers one
 * call at a time, so on the shared engine every Hint and Check pressed meanwhile would wait for it.
 *
 * Its own runtime too, loaded afresh — out of the browser's cache after the first visit — and it
 * is for the caller to `stop` it, which is also the only way to abandon a solve part way through.
 * Null where there is nothing to start it in, as for `startEngine`.
 */
export function spawnEngine(): StoppableEngine | null {
  if (typeof Worker === 'undefined') return null;

  try {
    return new WorkerEngine();
  } catch (error) {
    console.warn('The solver could not be started.', error);
    return null;
  }
}
