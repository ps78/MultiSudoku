import type { Bench, Detection, LiveFrame, Reading, ScanReply, ScanRequest } from './protocol';
// The worker's address rather than the worker, so that `offline.ts` can fetch the same file into the
// service worker's cache without starting it.
import scanWorkerUrl from './scan.worker?worker&url';
import { FIND_LONG_SIDE, READ_LONG_SIDE } from './read';

/**
 * The page's side of the scan worker: one worker, started on first use, and a promise per call.
 *
 * `busy` is there for a camera loop, which should drop a frame rather than queue it behind one the
 * worker has not finished: a queue of frames is a picture that lags further behind the paper with
 * every one.
 */
export interface Scanner {
  readonly busy: boolean;
  /**
   * Where the grid is in a picture. `grab` in the answer is the time spent here turning the source
   * into something the worker can be handed, which a camera loop pays on every frame.
   */
  detect(source: ImageBitmapSource, options?: { longSide?: number; debug?: boolean }): Promise<Detection & { grab: number }>;
  /** Where the grid is in a still, and what is printed in each of its cells. */
  read(source: ImageBitmapSource, options?: { debug?: boolean }): Promise<Reading>;
  /**
   * One frame of the camera into the worker's tracker, which keeps the votes between frames.
   * `reset` starts it afresh. `grab` is as for `detect`.
   */
  track(source: ImageBitmapSource, options?: TrackOptions): Promise<LiveFrame & { grab: number }>;
  /** Times the last detection again `runs` times, in the worker. */
  bench(runs: number): Promise<Bench>;
}

/** What one frame of the camera is asked to do: `reset` starts the tracker afresh, and the rest is `Effort`. */
export interface TrackOptions {
  reset?: boolean;
  findSide?: number;
  readSide?: number;
  readCells?: boolean;
}

/** The frame's longer side, unless asked otherwise. */
export const DEFAULT_LONG_SIDE = 640;

type Pending = { resolve: (value: Detection | Reading | LiveFrame | Bench) => void; reject: (error: Error) => void };

class WorkerScanner implements Scanner {
  private next = 0;
  private inFlight = 0;
  private readonly pending = new Map<number, Pending>();
  private readonly worker = new Worker(scanWorkerUrl, { type: 'module' });

  constructor() {
    this.worker.addEventListener('message', (event: MessageEvent<ScanReply>) => {
      const reply = event.data;
      const waiting = this.pending.get(reply.id);
      this.pending.delete(reply.id);
      this.inFlight--;
      if ('error' in reply) waiting?.reject(new Error(reply.error));
      else waiting?.resolve(reply.result);
    });
    this.worker.addEventListener('error', (event) => {
      const error = new Error(event.message || 'The scanner stopped.');
      for (const waiting of this.pending.values()) waiting.reject(error);
      this.pending.clear();
      this.inFlight = 0;
    });
  }

  get busy() {
    return this.inFlight > 0;
  }

  async detect(source: ImageBitmapSource, options: { longSide?: number; debug?: boolean } = {}) {
    const start = performance.now();
    const bitmap = await createImageBitmap(source);
    const grab = performance.now() - start;
    const detection = (await this.send(
      {
        id: this.next++,
        kind: 'detect',
        bitmap,
        longSide: options.longSide ?? DEFAULT_LONG_SIDE,
        debug: options.debug ?? false,
      },
      [bitmap],
    )) as Detection;
    return { ...detection, grab };
  }

  async read(source: ImageBitmapSource, options: { debug?: boolean } = {}) {
    const bitmap = await createImageBitmap(source);
    return (await this.send({ id: this.next++, kind: 'read', bitmap, debug: options.debug ?? false }, [bitmap])) as Reading;
  }

  async track(source: ImageBitmapSource, options: TrackOptions = {}) {
    const start = performance.now();
    const bitmap = await createImageBitmap(source);
    const grab = performance.now() - start;
    const request = {
      id: this.next++,
      kind: 'track' as const,
      bitmap,
      reset: options.reset ?? false,
      findSide: options.findSide ?? FIND_LONG_SIDE,
      readSide: options.readSide ?? READ_LONG_SIDE,
      readCells: options.readCells ?? true,
    };
    const frame = (await this.send(request, [bitmap])) as LiveFrame;
    return { ...frame, grab };
  }

  bench(runs: number) {
    return this.send({ id: this.next++, kind: 'bench', runs }) as Promise<Bench>;
  }

  private send(request: ScanRequest, transfer: Transferable[] = []) {
    this.inFlight++;
    return new Promise<Detection | Reading | LiveFrame | Bench>((resolve, reject) => {
      this.pending.set(request.id, { resolve, reject });
      this.worker.postMessage(request, transfer);
    });
  }
}

let started: Scanner | null = null;

/** The app's scanner, started the first time this is asked; null where there are no workers. */
export function startScanner(): Scanner | null {
  if (started) return started;
  if (typeof Worker === 'undefined') return null;
  started = new WorkerScanner();
  return started;
}
