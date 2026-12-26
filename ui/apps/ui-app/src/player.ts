/**
 * Who is playing, as far as this browser is concerned.
 *
 * The roster lives on the server — a player is a row, so a solve recorded on a phone is there on
 * the laptop — but *which of them is sitting here* is a fact about this device, and nothing else
 * would know it. It is the one piece of player state that belongs in `localStorage`.
 *
 * There is no login. An installation is a household: you say which of you it is, the same way you
 * pick a profile on a television, and the answer is remembered until somebody says otherwise.
 */
import { api, type Hint } from '@multisudoku/shared';

const STORAGE_KEY = 'multisudoku:player';

/**
 * Tells the API client who is playing, so that the requests which are first-person — recording a
 * solve — arrive as somebody.
 *
 * A development path, and only that: it works because a host started by `run_player_local.ps1` is
 * told to accept it, and a published host is not and will not. Sign-in replaces it; until then this
 * is what keeps the local player UI able to record anything.
 */
function announce(playerId: string | null): void {
  api.playerId = playerId;
}

/** The player chosen on this device, or null when nobody has said yet. */
export function chosenPlayer(): string | null {
  try {
    return localStorage.getItem(STORAGE_KEY);
  } catch {
    // unavailable storage is the same as nobody having chosen: it must not stop a game starting
    return null;
  }
}

/** Remembers who is playing. Null forgets, which is how "not me" is said. */
export function choosePlayer(playerId: string | null): void {
  announce(playerId);

  try {
    if (playerId) localStorage.setItem(STORAGE_KEY, playerId);
    else localStorage.removeItem(STORAGE_KEY);
  } catch {
    /* the game goes on; it just will not be remembered next time */
  }
}

/**
 * What identifies a hint, so that being told the same thing twice counts once.
 *
 * A hint is a technique acting on cells. Pressing Hint, looking away and pressing it again returns
 * the identical step — the board has not moved, so the solver has not either — and counting the
 * presses would measure the finger rather than the help. Two hints are the same when they name the
 * same technique, the same cells and the same symbols.
 *
 * Being told where the board has gone wrong is help too, and is keyed the same way: by what was
 * said and about which cells.
 */
export function hintKey(hint: Hint): string {
  const cells = (ids: readonly number[]) => [...ids].sort((a, b) => a - b).join(',');

  if (hint.wrongValues.length > 0) return `wrong values|${cells(hint.wrongValues)}`;
  if (hint.missingCandidates.length > 0) return `missing candidates|${cells(hint.missingCandidates)}`;

  const step = hint.step;
  if (!step) return '';

  const changes = step.changes
    .map((change) => `${change.cellId}:${[...change.symbols].sort().join('')}`)
    .sort()
    .join(',');

  return `${step.strategy}|${changes}`;
}

// Whoever was chosen last time, as soon as this module is loaded: the choice is restored from
// storage before the first render, and the client has to know about it by the time the first
// request goes out.
announce(chosenPlayer());
