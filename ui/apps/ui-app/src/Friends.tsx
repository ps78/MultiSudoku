import { useEffect, useState } from 'react';
import { ApiError, api, navigate, useAsync, type PlayerRelation } from '@multisudoku/shared';
import { AppBar } from './Chrome';

/** How long the search waits after the last key before asking, so a name is not asked for per letter. */
const SEARCH_DELAY_MS = 250;

/**
 * Whether a query is one the server will act on: two characters of a name, or anything with an `@`
 * in it — an address, which only ever matches whole. Mirrors `FriendLibrary.SearchAsync`, so the
 * screen does not ask a question it knows the answer to.
 */
function searchable(query: string): boolean {
  const trimmed = query.trim();
  return trimmed.includes('@') || trimmed.length >= 2;
}

interface FriendsProps {
  playerName: string;
  playerId: string | null;
}

/**
 * Who sees your solves, and whose you see.
 *
 * **A friendship is both people saying yes.** Asking leaves a request on the other side; it shows
 * on their home screen, and nothing is shared until they accept. Saying no in any form — declining,
 * withdrawing, or ending a friendship — leaves both people where they were before anybody asked, so
 * there is no record of a refusal to see or to feel awkward about.
 *
 * **What a friend sees is every puzzle you finish**: the time of your first solve and the help it
 * took. Not the games you are in the middle of — those stay yours, friend or not.
 *
 * Somebody is found by part of their name, or by their whole address. Only whole: matching part of
 * an address would be a way to read everybody's a letter at a time, and the result shows the name
 * anyway, never the address.
 */
export function Friends({ playerName, playerId }: FriendsProps) {
  const friends = useAsync(
    () => (playerId ? api.getFriends(playerId) : Promise.resolve(null)),
    [playerId],
  );

  const [query, setQuery] = useState('');
  const [matches, setMatches] = useState<PlayerRelation[] | null>(null);
  const [searchError, setSearchError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  /** Bumped after every change, so the search below asks again and shows where things now stand. */
  const [version, setVersion] = useState(0);

  useEffect(() => {
    if (!playerId || !searchable(query)) {
      setMatches(null);
      setSearchError(null);
      return;
    }

    let live = true;
    const timer = window.setTimeout(() => {
      api
        .searchPlayers(playerId, query.trim())
        .then((found) => {
          if (live) {
            setMatches(found);
            setSearchError(null);
          }
        })
        .catch((err: unknown) => {
          if (live) setSearchError(err instanceof ApiError ? err.message : String(err));
        });
    }, SEARCH_DELAY_MS);

    return () => {
      live = false;
      window.clearTimeout(timer);
    };
  }, [playerId, query, version]);

  /** Does one thing to a friendship, then reads where everything stands again. */
  const act = async (change: () => Promise<unknown>) => {
    setBusy(true);
    setError(null);
    try {
      await change();
      friends.reload();
      setVersion((v) => v + 1);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const ask = (otherId: string) => act(() => api.requestFriend(playerId!, otherId));
  const drop = (otherId: string) => act(() => api.removeFriend(playerId!, otherId));

  const end = (otherId: string, name: string) => {
    if (!window.confirm(`Stop being friends with ${name}? Neither of you will see the other's solves.`)) return;
    void drop(otherId);
  };

  const incoming = friends.data?.incoming ?? [];
  const outgoing = friends.data?.outgoing ?? [];
  const accepted = friends.data?.friends ?? [];

  return (
    <div className="app">
      <AppBar title="Friends" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {!playerId ? (
          <p className="muted pad-in">
            Nobody is playing on this device. Choose who is playing from the menu, and then find
            the people you would like to compare solves with.
          </p>
        ) : (
          <>
            {error && <p className="banner error">{error}</p>}

            <label className="friend-search">
              <span className="section-head">Find somebody</span>
              <input
                type="search"
                value={query}
                placeholder="Part of a name, or a whole email address"
                autoComplete="off"
                autoCapitalize="off"
                spellCheck={false}
                onChange={(event) => setQuery(event.target.value)}
              />
            </label>

            {searchError && <p className="banner error">{searchError}</p>}

            {matches && matches.length === 0 && (
              <p className="muted pad-in">
                Nobody here by that. A name matches any part of it; an address only matches whole.
              </p>
            )}

            {matches && matches.length > 0 && (
              <ul className="cards">
                {matches.map((match) => (
                  <li key={match.id}>
                    <div className="card quiet">
                      <span className="card-text">
                        <span className="card-name">{match.name}</span>
                        <span className="card-blurb">{describeRelation(match.relation)}</span>
                      </span>
                      <RelationActions
                        relation={match.relation}
                        busy={busy}
                        onAsk={() => void ask(match.id)}
                        onDrop={() => void drop(match.id)}
                      />
                    </div>
                  </li>
                ))}
              </ul>
            )}

            {friends.loading && <p className="muted pad-in">Loading…</p>}
            {friends.error && <p className="banner error">{friends.error}</p>}

            {incoming.length > 0 && (
              <>
                <h2 className="section-head">Waiting for you</h2>
                <ul className="cards">
                  {incoming.map((request) => (
                    <li key={request.id}>
                      <div className="card quiet">
                        <span className="card-text">
                          <span className="card-name">{request.name}</span>
                          <span className="card-blurb">Would like to compare solves with you</span>
                        </span>
                        <RelationActions
                          relation="incoming"
                          busy={busy}
                          onAsk={() => void ask(request.id)}
                          onDrop={() => void drop(request.id)}
                        />
                      </div>
                    </li>
                  ))}
                </ul>
              </>
            )}

            <h2 className="section-head">Friends</h2>
            {friends.data && accepted.length === 0 && (
              <p className="muted pad-in">
                Nobody yet. Find somebody above and ask; once they say yes, each of you sees every
                puzzle the other finishes.
              </p>
            )}
            {accepted.length > 0 && (
              <ul className="cards">
                {accepted.map((friend) => (
                  <li key={friend.id}>
                    <div className="card row">
                      {/* to the leaderboard's list of solves with this friend picked out: one
                          place to see what anybody has solved, rather than a page per friend */}
                      <button
                        className="card-open"
                        title={`Everything ${friend.name} has solved, beside your own`}
                        onClick={() => navigate(`leaderboard/solves/${friend.id}`)}
                      >
                        <span className="card-text">
                          <span className="card-name">{friend.name}</span>
                          <span className="card-blurb">
                            {friend.solved === 1 ? '1 puzzle solved' : `${friend.solved} puzzles solved`}
                          </span>
                        </span>
                      </button>
                      <button
                        className="chip"
                        disabled={busy}
                        onClick={() => end(friend.id, friend.name)}
                      >
                        Remove
                      </button>
                    </div>
                  </li>
                ))}
              </ul>
            )}

            {outgoing.length > 0 && (
              <>
                <h2 className="section-head">Asked</h2>
                <ul className="cards">
                  {outgoing.map((request) => (
                    <li key={request.id}>
                      <div className="card quiet">
                        <span className="card-text">
                          <span className="card-name">{request.name}</span>
                          <span className="card-blurb">Waiting for them to say yes</span>
                        </span>
                        <RelationActions
                          relation="outgoing"
                          busy={busy}
                          onAsk={() => void ask(request.id)}
                          onDrop={() => void drop(request.id)}
                        />
                      </div>
                    </li>
                  ))}
                </ul>
              </>
            )}

            <p className="note">
              A friend sees every puzzle you finish — the time of your first solve, and the hints,
              checks and filled-in marks it took — and you see theirs. The games you are in the
              middle of stay yours.
            </p>
          </>
        )}
      </div>
    </div>
  );
}

/** Where somebody stands with you, as a line under their name. */
function describeRelation(relation: PlayerRelation['relation']): string {
  switch (relation) {
    case 'friend':
      return 'Friends';
    case 'incoming':
      return 'Would like to compare solves with you';
    case 'outgoing':
      return 'Asked — waiting for them to say yes';
    default:
      return 'Not connected';
  }
}

interface RelationActionsProps {
  relation: PlayerRelation['relation'];
  busy: boolean;
  onAsk: () => void;
  onDrop: () => void;
}

/** What can be done about where somebody stands: ask, answer, or take a question back. */
function RelationActions({ relation, busy, onAsk, onDrop }: RelationActionsProps) {
  switch (relation) {
    case 'none':
      return (
        <button className="chip" disabled={busy} onClick={onAsk}>
          Ask
        </button>
      );
    case 'incoming':
      return (
        <span className="card-actions">
          <button className="chip primary" disabled={busy} onClick={onAsk}>
            Accept
          </button>
          <button className="chip" disabled={busy} onClick={onDrop}>
            Decline
          </button>
        </span>
      );
    case 'outgoing':
      return (
        <button className="chip" disabled={busy} onClick={onDrop}>
          Withdraw
        </button>
      );
    default:
      return null;
  }
}
