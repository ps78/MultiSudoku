import { describe, expect, it, vi } from 'vitest';
import type { Geometry, Hint, Puzzle, SolveResult } from '@multisudoku/shared';
import type { Engine, EngineOp } from './engine';
import { createSolver } from './solver';

const RECIPE = { kind: 'standard', blockRows: 2, blockCols: 2 };
const SOLVED: SolveResult = { solutionCount: 1, values: '1234341221434321', state: 'Solved', iterations: 3, elapsedMs: 1 };
const HINT: Hint = {
  step: { index: 0, strategy: 'Full house', level: 'Beginner', priority: 1, type: 'Cell', changes: [{ cellId: 0, cellName: 'a', symbols: ['1'] }] },
  wrongValues: [],
  missingCandidates: [],
};

function server() {
  return {
    getGeometry: vi.fn(async () => ({ recipe: RECIPE }) as unknown as Geometry),
    solve: vi.fn(async () => ({ ...SOLVED, iterations: 99 })),
    describe: vi.fn(async () => ({
      // out of order on purpose: the answer is in cell-id order whatever the server sends
      cells: [
        { id: 1, given: false, candidates: ['2', '3'] },
        { id: 0, value: '1', given: true, candidates: [] },
      ],
    }) as unknown as Puzzle),
    hint: vi.fn(async () => null),
  };
}

/** An engine that answers from a table, or throws, and records what it was asked. */
function engine(ready: boolean, answers: Partial<Record<EngineOp, string | Error>>) {
  const calls: [EngineOp, ...(string | number)[]][] = [];
  const local: Engine = {
    ready,
    call: async (op, ...args) => {
      calls.push([op, ...args]);
      const answer = answers[op];
      if (answer instanceof Error) throw answer;
      return answer ?? 'null';
    },
  };
  return { local, calls };
}

describe('createSolver', () => {
  it('asks the server while there is no engine to ask', async () => {
    const remote = server();
    const solver = createSolver(remote, null);

    await expect(solver.solve('standard-4x4', '0'.repeat(16), 1)).resolves.toMatchObject({ iterations: 99 });
    expect(remote.solve).toHaveBeenCalledWith({ geometryId: 'standard-4x4', values: '0'.repeat(16) }, 1);
    expect(remote.getGeometry).not.toHaveBeenCalled();
  });

  it('asks the server while the engine is still loading, rather than waiting for it', async () => {
    const remote = server();
    const { local, calls } = engine(false, { Solve: JSON.stringify(SOLVED) });

    await createSolver(remote, local).solve('standard-4x4', '0'.repeat(16));

    expect(remote.solve).toHaveBeenCalled();
    expect(calls).toHaveLength(0);
  });

  it('solves in the browser once the engine is ready, naming the shape by its recipe', async () => {
    const remote = server();
    const { local, calls } = engine(true, { Solve: JSON.stringify(SOLVED) });

    await expect(createSolver(remote, local).solve('standard-4x4', '0'.repeat(16), 1)).resolves.toEqual(SOLVED);

    expect(calls).toEqual([['Solve', JSON.stringify(RECIPE), '0'.repeat(16), 1]]);
    expect(remote.solve).not.toHaveBeenCalled();
  });

  it('fetches a recipe once per shape', async () => {
    const remote = server();
    const { local } = engine(true, { Solve: JSON.stringify(SOLVED) });
    const solver = createSolver(remote, local);

    await solver.solve('standard-4x4', '0'.repeat(16));
    await solver.solve('standard-4x4', '1'.repeat(16));

    expect(remote.getGeometry).toHaveBeenCalledTimes(1);
  });

  it('falls back to the server when the engine throws', async () => {
    const remote = server();
    const { local } = engine(true, { Solve: new Error('VTable setup failed') });
    vi.spyOn(console, 'warn').mockImplementation(() => undefined);

    await expect(createSolver(remote, local).solve('standard-4x4', '0'.repeat(16))).resolves.toMatchObject({ iterations: 99 });
  });

  it('gives candidates per cell in cell-id order, nothing for a cell with a value, from either side', async () => {
    const remote = server();
    const { local } = engine(true, { Candidates: JSON.stringify(['', '23']) });

    await expect(createSolver(remote, local).candidates('standard-4x4', '10')).resolves.toEqual([[], ['2', '3']]);
    await expect(createSolver(remote, null).candidates('standard-4x4', '10')).resolves.toEqual([[], ['2', '3']]);
  });

  it('hands the engine the hint request without the geometry id, and reads its null as nothing to say', async () => {
    const remote = server();
    const { local, calls } = engine(true, { Hint: JSON.stringify(HINT) });
    const request = { geometryId: 'standard-4x4', values: '0'.repeat(16), clues: '0'.repeat(16), marks: ['12'] };

    await expect(createSolver(remote, local).hint(request)).resolves.toEqual(HINT);
    expect(JSON.parse(String(calls[0]?.[2]))).toEqual({ values: request.values, clues: request.clues, marks: ['12'] });

    const quiet = engine(true, {});
    await expect(createSolver(remote, quiet.local).hint(request)).resolves.toBeNull();
    expect(remote.hint).not.toHaveBeenCalled();
  });

  it("counts solutions with the engine's CountSolutions, and with the server's solve until it has loaded", async () => {
    const remote = server();
    const { local, calls } = engine(true, { CountSolutions: '2' });

    await expect(createSolver(remote, local).countSolutions('standard-4x4', '0'.repeat(16))).resolves.toBe(2);
    expect(calls[0]?.[0]).toBe('CountSolutions');
    expect(remote.solve).not.toHaveBeenCalled();

    await expect(createSolver(remote, null).countSolutions('standard-4x4', '0'.repeat(16))).resolves.toBe(1);
    expect(remote.solve).toHaveBeenCalledWith({ geometryId: 'standard-4x4', values: '0'.repeat(16) }, 2);
  });

  it('analyses in a worker of its own, never the shared one, and stops it once answered', async () => {
    const remote = server();
    const shared = engine(true, {});
    const analysis = { solved: true, applications: { 'Full house': 4 } };
    const apart = engine(true, { Analyze: JSON.stringify(analysis) });
    const stop = vi.fn();

    const solver = createSolver(remote, shared.local, () => ({ ...apart.local, stop }));

    await expect(solver.analyze('standard-4x4', '0'.repeat(16))).resolves.toEqual(analysis);
    expect(apart.calls).toEqual([['Analyze', JSON.stringify(RECIPE), '0'.repeat(16)]]);
    expect(shared.calls).toEqual([]);
    expect(stop).toHaveBeenCalled();
  });

  it('stops the analysis when it is abandoned, and says so where there is no worker to run it in', async () => {
    const remote = server();
    const stop = vi.fn();
    let answer: (value: string) => void = () => {};
    const slow = {
      ready: true,
      call: () => new Promise<string>((resolve) => (answer = resolve)),
      stop,
    };

    const leaving = new AbortController();
    const pending = createSolver(remote, null, () => slow).analyze('standard-4x4', '0'.repeat(16), leaving.signal);
    await vi.waitFor(() => expect(remote.getGeometry).toHaveBeenCalled());
    await Promise.resolve();
    leaving.abort();
    expect(stop).toHaveBeenCalled();
    answer('{}');
    await pending;

    await expect(createSolver(remote, null).analyze('standard-4x4', '0'.repeat(16))).rejects.toThrow(/cannot run/);
  });
});
