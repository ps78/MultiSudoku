/// <reference lib="webworker" />
import { geometryOf } from '../model/geometry';
import type { KeyMoveOption } from '../model/solver';
import { analyseStall } from './analysis';

/**
 * Works out a stall off the page's thread: every single-digit move on offer, played forward to see
 * what it sets off. Ten to fifteen milliseconds on a fast desktop and several times that on a phone —
 * enough to make a turning cube jump if the page's thread did it.
 */

export interface AnalysisRequest {
  id: number;
  values: Uint8Array;
  struck: Uint16Array;
}

export interface AnalysisReply {
  id: number;
  options: KeyMoveOption[];
}

const geo = geometryOf('cube');

self.addEventListener('message', (event: MessageEvent<AnalysisRequest>) => {
  const { id, values, struck } = event.data;
  const reply: AnalysisReply = { id, options: analyseStall(geo, values, struck) };
  (self as unknown as DedicatedWorkerGlobalScope).postMessage(reply);
});
