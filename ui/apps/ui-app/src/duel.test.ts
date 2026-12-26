import { describe, expect, it } from 'vitest';
import type { Duel } from '@multisudoku/shared';
import { describeDuel, duelRecord, isLive, newer, ownFilled, sidesOf } from './duel';

function duel(overrides: Partial<Duel> = {}): Duel {
  return {
    id: 'd1',
    puzzleId: 'p',
    geometryId: 'standard-9x9',
    name: 'Daily',
    shape: '9x9',
    clues: '1000',
    challenger: { id: 'player', name: 'Player', filled: 2 },
    opponent: { id: 'friend', name: 'Friend', filled: 1 },
    blanks: 3,
    state: 'playing',
    version: 1,
    createdAt: '2026-10-10T10:00:00Z',
    ...overrides,
  };
}

describe('a duel, seen from one side', () => {
  it('puts the reader first whichever side of it they are on', () => {
    expect(sidesOf(duel(), 'friend').me.name).toBe('Friend');
    expect(sidesOf(duel(), 'friend').rival.name).toBe('Player');
  });

  it('says what a home-screen line should, for each side of a challenge', () => {
    expect(describeDuel(duel({ state: 'invited' }), 'friend')).toBe('Player challenges you to a duel');
    expect(describeDuel(duel({ state: 'invited' }), 'player')).toBe('Waiting for Friend to accept your duel');
    expect(describeDuel(duel(), 'player')).toBe('Your duel with Friend is on — back to it');
  });

  it('keeps the newer of two copies, whichever arrives last', () => {
    const later = duel({ version: 5 });

    expect(newer(later, duel({ version: 4 }))).toBe(later);
    expect(newer(duel({ version: 4 }), later)).toBe(later);
    expect(newer(later, duel({ id: 'other', version: 1 })).id).toBe('other');
  });

  it('is live until it is over', () => {
    expect(isLive(duel({ state: 'countdown' }))).toBe(true);
    expect(isLive(duel({ state: 'over', outcome: 'declined' }))).toBe(false);
  });

  it('counts only the cells the clues left empty', () => {
    expect(ownFilled('1230', '1000')).toBe(2);
  });
});

describe('duel points', () => {
  it('are one per duel won, on the board or by forfeit, and nothing for one never raced', () => {
    const record = duelRecord(
      [
        duel({ id: 'a', state: 'over', outcome: 'solved', winnerId: 'player' }),
        duel({ id: 'b', state: 'over', outcome: 'forfeit', winnerId: 'player' }),
        duel({ id: 'c', state: 'over', outcome: 'solved', winnerId: 'friend' }),
        duel({ id: 'd', state: 'over', outcome: 'aborted' }),
        duel({ id: 'e', state: 'playing' }),
      ],
      'player',
    );

    expect(record.points).toBe(2);
    expect(record.rivals).toEqual([{ id: 'friend', name: 'Friend', wins: 2, losses: 1 }]);
  });
});
