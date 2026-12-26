import type { Player } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { PersonIcon } from './Icons';

interface AccountProps {
  /** Everybody who plays here. Empty until the roster has been read. */
  players: Player[];
  /** Who is playing on this device, or null when nobody has said. */
  playerId: string | null;
  onChoosePlayer: (playerId: string | null) => void;
  /**
   * The player this browser is signed in as, or null on a household machine where somebody is
   * chosen from a list instead. Which of the two decides whether this screen is a control or a
   * fact with a way out.
   */
  signedInAs: Player | null;
  onSignOut: () => void;
}

/**
 * Who is playing, and what that decides.
 *
 * It decides whose record a finished puzzle goes into, which is why it is worth being able to see
 * before starting one rather than discovering afterwards. It used to sit at the top of the first
 * screen for that reason; the menu is a better home for it now that the first screen is a way in
 * rather than a list, and the menu shows the name on its face so it is still visible without a tap.
 *
 * Two shapes, because there are two ways in. A published host signs somebody in with an address and
 * a code, so there is exactly one person this could be and the only thing to offer is the way out.
 * A household machine takes a name off a list, the way a television does, and "Nobody" is a real
 * answer there: it means play without keeping score.
 */
export function Account({
  players,
  playerId,
  onChoosePlayer,
  signedInAs,
  onSignOut,
}: AccountProps) {
  const current = signedInAs ?? players.find((player) => player.id === playerId) ?? null;

  return (
    <div className="app">
      <AppBar title="Who is playing" back="" backLabel="Home" playerName={current?.name ?? 'you'} />

      <div className="scroll">
        <div className="whoami">
          <span className="whoami-badge">
            <PersonIcon size={28} />
          </span>
          <span className="whoami-text">
            <span className="whoami-name">{current?.name ?? 'Nobody'}</span>
            <span className="whoami-blurb">
              {current
                ? current.solved === 1
                  ? '1 puzzle solved'
                  : `${current.solved} puzzles solved`
                : 'Playing without keeping score'}
            </span>
          </span>
        </div>

        {signedInAs ? (
          <>
            <p className="note">
              Signed in on this device. Signing out revokes the session on the server as well as
              clearing it here, so a token copied somewhere stops working rather than merely being
              forgotten. What is on a board stays: a half-finished puzzle is in this browser and is
              nobody else's business.
            </p>
            <div className="pad-in">
              <button className="wide-button" onClick={onSignOut}>
                Sign out
              </button>
            </div>
          </>
        ) : (
          <>
            <h2 className="section-head">Play as</h2>
            <ul className="cards">
              {players.map((player) => (
                <li key={player.id}>
                  <button
                    className={player.id === playerId ? 'card chosen' : 'card'}
                    aria-pressed={player.id === playerId}
                    // one of several, not a switch: a plain click
                    data-sound="click"
                    onClick={() => onChoosePlayer(player.id)}
                  >
                    <span className="card-text">
                      <span className="card-name">{player.name}</span>
                      <span className="card-blurb">
                        {player.solved === 1 ? '1 puzzle solved' : `${player.solved} puzzles solved`}
                      </span>
                    </span>
                  </button>
                </li>
              ))}
              <li>
                <button
                  className={playerId === null ? 'card chosen' : 'card'}
                  aria-pressed={playerId === null}
                  data-sound="click"
                  onClick={() => onChoosePlayer(null)}
                >
                  <span className="card-text">
                    <span className="card-name">Nobody</span>
                    <span className="card-blurb">Play without keeping score</span>
                  </span>
                </button>
              </li>
            </ul>
            <p className="note">
              A player is a row on the server, so a solve recorded on a phone is there on the laptop.
              Which of them is sitting here is the one thing this device remembers.
            </p>
          </>
        )}
      </div>
    </div>
  );
}
