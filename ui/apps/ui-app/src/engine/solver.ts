import type { ApiClient, GeometryRecipe, Hint, HintRequest, SolveResult, StrategyLevel } from '@multisudoku/shared';
import type { Engine, StoppableEngine } from './engine';

/**
 * The three questions the player asks a solver: the answer, the candidates, and what would help
 * next.
 *
 * Each is put to the engine in this browser when it is ready and to the server when it is not —
 * still loading, never loaded, or throwing on this one call. The answers are the same either way:
 * the engine is the server's code compiled to WebAssembly, `HintFinder` behind both hints, and
 * `TestPuzzleEngine` holds every answer to the server's as JSON. So a caller cannot tell which one
 * answered, and nothing it records — a hint key, a check — depends on it.
 */
export interface Solver {
  /** A brute-force solve; `maxSolutions` of 1 is the answer, 2 asks whether it is the only one. */
  solve(geometryId: string, values: string, maxSolutions?: number): Promise<SolveResult>;

  /**
   * How many solutions the values have, up to two: 0 none, 1 a proper puzzle, 2 more than one.
   *
   * The engine's `CountSolutions`, which proves there is no second solution without exhausting a
   * brute-force search — see *Known traps* in AGENTS.md. The server has no such endpoint for a
   * player, so until the engine has loaded this is the server's `solve(…, 2)`, which is the same
   * answer and fast for what asks it: the scanner, which only reads a 9x9.
   */
  countSolutions(geometryId: string, values: string): Promise<number>;

  /**
   * What the engine derives from the values alone, per cell in cell-id order: the symbols for an
   * empty cell, nothing for one holding a value. What Fill marks writes.
   */
  candidates(geometryId: string, values: string): Promise<string[][]>;

  /** The next deduction from the player's own marks, or what is wrong with the board; null when nothing applies. */
  hint(request: HintRequest): Promise<Hint | null>;

  /**
   * A full human solve of the clues — the one a rating is measured from — for the solution path of
   * a puzzle whose stored rating does not say how often each technique was applied.
   *
   * **This device only, and in a worker of its own** (`spawnEngine`), stopped when the answer is in
   * or `signal` aborts. The server's analysis is an admin job, not something to hand every player:
   * on a cross it is seconds of a shared Pi. And not on the shared engine either, which answers
   * Hint and Check one call at a time and would hold them for as long as this takes.
   */
  analyze(geometryId: string, values: string, signal?: AbortSignal): Promise<Analysis>;
}

/** What `analyze` answers: `EngineAnalysis` in src/Engine/Contracts.cs, field for field. */
export interface Analysis {
  level: StrategyLevel;
  maxLevel: StrategyLevel;
  solved: boolean;
  /** Changed cells in the path. */
  stepCount: number;
  backtrackCount: number;
  totalScore: number;
  elapsedMs: number;
  /** How often each technique was applied, as `Rating.strategyApplications` counts it. */
  applications: Record<string, number>;
  effort: number;
  deductionCount: number;
  /** Cells the solve left empty; 0 when it finished. */
  cellsLeft: number;
}

type Server = Pick<ApiClient, 'getGeometry' | 'solve' | 'describe' | 'hint'>;

export function createSolver(
  server: Server,
  engine: Engine | null,
  spawn: () => StoppableEngine | null = () => null,
): Solver {
  // The engine names a shape by its recipe, which comes with the geometry. Fetched once per shape
  // per visit: a recipe only changes while no puzzle is laid out on the shape, so none of these can.
  const recipes = new Map<string, Promise<string>>();

  const recipeOf = (geometryId: string): Promise<string> => {
    let recipe = recipes.get(geometryId);
    if (!recipe) {
      recipe = server.getGeometry(geometryId).then((geometry) => JSON.stringify(geometry.recipe satisfies GeometryRecipe));
      recipe.catch(() => recipes.delete(geometryId));
      recipes.set(geometryId, recipe);
    }
    return recipe;
  };

  /** The engine's answer, or the server's when the engine cannot give one. */
  async function either<T>(
    geometryId: string,
    local: (recipe: string, engine: Engine) => Promise<T>,
    remote: () => Promise<T>,
  ): Promise<T> {
    if (!engine?.ready) return remote();

    try {
      return await local(await recipeOf(geometryId), engine);
    } catch (error) {
      console.warn('Asking the server: the solver in this browser could not answer.', error);
      return remote();
    }
  }

  return {
    solve: (geometryId, values, maxSolutions = 2) =>
      either(
        geometryId,
        async (recipe, local) => JSON.parse(await local.call('Solve', recipe, values, maxSolutions)) as SolveResult,
        () => server.solve({ geometryId, values }, maxSolutions),
      ),

    countSolutions: (geometryId, values) =>
      either(
        geometryId,
        async (recipe, local) => Number(await local.call('CountSolutions', recipe, values)),
        async () => Math.min(2, (await server.solve({ geometryId, values }, 2)).solutionCount),
      ),

    candidates: (geometryId, values) =>
      either(
        geometryId,
        async (recipe, local) =>
          (JSON.parse(await local.call('Candidates', recipe, values)) as string[]).map((cell) => [...cell]),
        async () => {
          // placed by id rather than taken in order: a cell the server leaves out is one with nothing to offer
          const candidates: string[][] = Array.from({ length: values.length }, () => []);
          for (const cell of (await server.describe({ geometryId, values })).cells ?? [])
            if (cell.value === undefined && cell.id < candidates.length) candidates[cell.id] = cell.candidates;
          return candidates;
        },
      ),

    hint: (request) =>
      either(
        request.geometryId,
        async (recipe, local) => {
          const { geometryId: _, ...rest } = request;
          return JSON.parse(await local.call('Hint', recipe, JSON.stringify(rest))) as Hint | null;
        },
        () => server.hint(request),
      ),

    analyze: async (geometryId, values, signal) => {
      const recipe = await recipeOf(geometryId);
      signal?.throwIfAborted();

      const apart = spawn();
      if (!apart) throw new Error('This browser cannot run the solver.');

      const stop = () => apart.stop();
      signal?.addEventListener('abort', stop);
      try {
        return JSON.parse(await apart.call('Analyze', recipe, values)) as Analysis;
      } finally {
        signal?.removeEventListener('abort', stop);
        apart.stop();
      }
    },
  };
}
