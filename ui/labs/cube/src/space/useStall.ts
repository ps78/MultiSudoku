import { useEffect, useRef, useState } from 'react';
import type { Geometry } from '../model/geometry';
import type { Board } from '../model/game';
import type { KeyMoveOption } from '../model/solver';
import { analyseStall } from './analysis';
import type { AnalysisReply, AnalysisRequest } from './analysis.worker';

/**
 * The key moves of the board on screen, worked out in a worker whenever the board stalls.
 *
 * Answers belong to the board they were asked about: only the reply to the latest question is
 * kept, and while the worker is busy the answer is null, which the page shows as looking. Where
 * there is no worker to be had, or it fails, the page works it out itself a moment later — a stutter
 * is better than a board that never lights.
 */
export interface Stall {
  board: Board;
  options: KeyMoveOption[];
}

export function useStall(geo: Geometry, board: Board | undefined, stalled: boolean): Stall | null {
  const [result, setResult] = useState<Stall | null>(null);
  const worker = useRef<Worker | null>(null);
  const broken = useRef(typeof Worker === 'undefined');
  const asked = useRef<{ id: number; board: Board | null }>({ id: 0, board: null });

  useEffect(() => () => worker.current?.terminate(), []);

  useEffect(() => {
    if (!board || !stalled || asked.current.board === board) return;
    const id = asked.current.id + 1;
    asked.current = { id, board };

    const onPage = () => {
      window.setTimeout(() => {
        if (asked.current.id === id) setResult({ board, options: analyseStall(geo, board.values, board.struck) });
      }, 0);
    };
    if (broken.current) return onPage();

    if (!worker.current) {
      const w = new Worker(new URL('./analysis.worker.ts', import.meta.url), { type: 'module' });
      w.addEventListener('message', (event: MessageEvent<AnalysisReply>) => {
        const latest = asked.current;
        if (event.data.id === latest.id && latest.board) setResult({ board: latest.board, options: event.data.options });
      });
      w.addEventListener('error', () => {
        broken.current = true;
        worker.current = null;
        w.terminate();
        const latest = asked.current;
        if (latest.board) setResult({ board: latest.board, options: analyseStall(geo, latest.board.values, latest.board.struck) });
      });
      worker.current = w;
    }
    const request: AnalysisRequest = { id, values: board.values.slice(), struck: board.struck.slice() };
    worker.current.postMessage(request, [request.values.buffer, request.struck.buffer]);
  }, [geo, board, stalled]);

  return result && result.board === board ? result : null;
}
