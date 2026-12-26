import { useCallback, useEffect, useMemo, useState } from 'react';
import {
  ApiError,
  api,
  useAsync,
  type Account,
  type AccountUpdate,
} from '@multisudoku/shared';

interface AccountsProps {
  onClose: () => void;
}

/** What the form is editing: somebody who does not exist yet, or somebody who does. */
type Subject = { kind: 'new' } | { kind: 'saved'; id: string };

/** The fields, as text boxes hold them. Kept apart from the {@link Account} they came from. */
interface Draft {
  name: string;
  email: string;
  isAdmin: boolean;
  enabled: boolean;
}

const EMPTY: Draft = { name: '', email: '', isAdmin: false, enabled: true };

/**
 * Who may sign in, and what they are allowed to do.
 *
 * The other side of the player list: that one is a roster of people who solve puzzles, and this is
 * the administration of their accounts — an address, an admin flag, and the switch that decides
 * whether they can get in at all.
 *
 * **Nobody is ever deleted here.** A player's solves are theirs and sit on leaderboards beside other
 * people's, so somebody who leaves is disabled rather than removed: they cannot sign in, every
 * device of theirs is signed out at once, and what they did is still true. Letting them back in is
 * one click, which is the other half of why the row stays.
 */
export function Accounts({ onClose }: AccountsProps) {
  const accounts = useAsync(() => api.getAccounts(), []);

  const [subject, setSubject] = useState<Subject>({ kind: 'new' });
  const [draft, setDraft] = useState<Draft>(EMPTY);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [saved, setSaved] = useState<string | null>(null);

  const rows = useMemo(() => accounts.data ?? [], [accounts.data]);

  const selected = useMemo(
    () => (subject.kind === 'saved' ? rows.find((row) => row.id === subject.id) ?? null : null),
    [rows, subject],
  );

  /**
   * Copies the server's version of somebody into the boxes, and nothing else.
   *
   * Apart from {@link edit} because it is also what happens *after* a save, where clearing the
   * message would take away the confirmation the save just produced.
   */
  const load = useCallback((account: Account) => {
    setDraft({
      name: account.name,
      email: account.email ?? '',
      isAdmin: account.isAdmin,
      enabled: account.enabled,
    });
  }, []);

  /** Puts somebody into the form. The list is the source of truth; the draft is a copy of it. */
  const edit = useCallback(
    (account: Account) => {
      setSubject({ kind: 'saved', id: account.id });
      load(account);
      setError(null);
      setSaved(null);
    },
    [load],
  );

  const startNew = useCallback(() => {
    setSubject({ kind: 'new' });
    setDraft(EMPTY);
    setError(null);
    setSaved(null);
  }, []);

  // Whenever the server's version of the selected row changes — a save, or the switch thrown from
  // the list — the boxes are filled from it again. That is what makes the form agree with the store
  // rather than with what was typed: an address is stored lowercased, so a row saved as
  // `You@Example.com` comes back as `you@example.com` and the form would otherwise go on
  // believing it had an unsaved change forever.
  //
  // It cannot fight with typing: `selected` comes from the list, which only changes when the list is
  // re-read, and typing changes the draft alone.
  useEffect(() => {
    if (selected) load(selected);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [selected?.id, selected?.name, selected?.email, selected?.isAdmin, selected?.enabled]);

  /**
   * What has actually been changed, so the request carries only that.
   *
   * A form holds every field whether or not it was touched, and posting all of them would make each
   * save a chance to write back a stale copy of everything the screen was not editing.
   */
  const changes = useMemo<AccountUpdate>(() => {
    if (!selected) return {};

    const update: AccountUpdate = {};

    if (draft.name.trim() !== selected.name) update.name = draft.name.trim();
    if (draft.email.trim() !== (selected.email ?? '')) update.email = draft.email.trim();
    if (draft.isAdmin !== selected.isAdmin) update.isAdmin = draft.isAdmin;
    if (draft.enabled !== selected.enabled) update.enabled = draft.enabled;

    return update;
  }, [draft, selected]);

  const dirty = subject.kind === 'new' ? draft.name.trim().length > 0 : Object.keys(changes).length > 0;

  const save = useCallback(async () => {
    setBusy(true);
    setError(null);
    setSaved(null);

    try {
      if (subject.kind === 'new') {
        const created = await api.createAccount({
          name: draft.name.trim(),
          email: draft.email.trim() || undefined,
          isAdmin: draft.isAdmin,
        });

        setSubject({ kind: 'saved', id: created.id });
        load(created);
        setSaved(`Added ${created.name}.`);
      } else {
        // An address cannot be cleared, so an empty box on a row that has one is somebody deleting
        // the text rather than asking for anything. Caught here so the answer is a sentence instead
        // of a 400 from the other end of the wire.
        if (selected?.email && draft.email.trim().length === 0)
          throw new ApiError(
            400,
            'An address cannot be taken away',
            'Turn Can sign in off instead — that is what stops somebody getting in, and it keeps their solves.',
          );

        const changed = await api.updateAccount(subject.id, changes);
        load(changed);
        setSaved(`Saved ${changed.name}.`);
      }

      accounts.reload();
    } catch (err: unknown) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  }, [accounts, changes, draft, load, selected, subject]);

  /** The switch on its own, from the list, because it is the thing done most often. */
  const setEnabled = useCallback(
    async (account: Account, enabled: boolean) => {
      setBusy(true);
      setError(null);
      setSaved(null);

      try {
        await api.updateAccount(account.id, { enabled });
        setSaved(enabled ? `${account.name} can sign in again.` : `${account.name} is signed out and locked out.`);
        accounts.reload();
      } catch (err: unknown) {
        setError(err instanceof ApiError ? err.message : String(err));
      } finally {
        setBusy(false);
      }
    },
    [accounts],
  );

  const status = error ?? saved;

  return (
    <div className="accounts">
      <aside className="panel left">
        <div className="panel-head">
          <h2>Accounts</h2>
          <button onClick={startNew} disabled={busy} title="Add somebody">
            New
          </button>
        </div>

        {accounts.loading && <p className="small muted">Reading…</p>}
        {accounts.error && <p className="small danger">{accounts.error}</p>}

        {!accounts.loading && rows.length === 0 && (
          <p className="small muted">Nobody here yet.</p>
        )}

        <ul className="list">
          {rows.map((account) => (
            <li key={account.id} className="row-with-actions">
              <button
                type="button"
                className={
                  subject.kind === 'saved' && subject.id === account.id ? 'row selected' : 'row'
                }
                onClick={() => edit(account)}
                title={account.email ?? 'No address: chosen from the list, cannot sign in'}
              >
                <span className={account.enabled ? 'name' : 'name muted'}>{account.name}</span>
                <span className="small muted">{account.email ?? 'no address'}</span>
                {account.isAdmin && <span className="tag admin">admin</span>}
                {!account.enabled && <span className="tag disabled">disabled</span>}
                {account.devices > 0 && (
                  <span className="small muted" title="Devices signed in now">
                    {account.devices} 📱
                  </span>
                )}
              </button>
              <button
                className="icon"
                onClick={() => void setEnabled(account, !account.enabled)}
                disabled={busy}
                title={
                  account.enabled
                    ? 'Stop them signing in, and sign out every device they are on now'
                    : 'Let them sign in again. They will need a new code.'
                }
              >
                {account.enabled ? '🚫' : '↩'}
              </button>
            </li>
          ))}
        </ul>

        <p className="small muted">
          Nobody is deleted. Somebody who leaves is disabled: their solves stay on the leaderboards,
          and letting them back in is one press.
        </p>
      </aside>

      <aside className="panel right">
        <div className="panel-head">
          <h2>{subject.kind === 'new' ? 'Somebody new' : selected?.name ?? 'Gone'}</h2>
          <button onClick={onClose} title="Back to the library and the board">
            Close
          </button>
        </div>

        <label className="field">
          <span>Name</span>
          <input
            value={draft.name}
            maxLength={128}
            onChange={(event) => setDraft((d) => ({ ...d, name: event.target.value }))}
            placeholder="Name"
          />
        </label>

        <label className="field">
          <span>Email</span>
          <input
            value={draft.email}
            maxLength={254}
            inputMode="email"
            onChange={(event) => setDraft((d) => ({ ...d, email: event.target.value }))}
            placeholder="you@example.com"
          />
        </label>

        <p className="small muted">
          The address is what they sign in with — a one-time code is sent to it, and there is no
          password. Leave it empty for a household player who is chosen from the list on this machine
          and has no way in from outside.
        </p>

        <label className="field check">
          <input
            type="checkbox"
            checked={draft.isAdmin}
            onChange={(event) => setDraft((d) => ({ ...d, isAdmin: event.target.checked }))}
          />
          <span>Administrator</span>
        </label>

        {subject.kind === 'saved' && (
          <label className="field check">
            <input
              type="checkbox"
              checked={draft.enabled}
              onChange={(event) => setDraft((d) => ({ ...d, enabled: event.target.checked }))}
            />
            <span>Can sign in</span>
          </label>
        )}

        <div className="panel-actions">
          <button onClick={() => void save()} disabled={busy || !dirty}>
            {subject.kind === 'new' ? 'Add' : 'Save'}
          </button>
          {subject.kind === 'saved' && (
            <button onClick={startNew} disabled={busy}>
              New
            </button>
          )}
        </div>

        {status && <p className={error ? 'small danger' : 'small'}>{status}</p>}

        {selected && (
          <dl className="facts">
            <dt>Id</dt>
            <dd>
              <code className="pid">{selected.id}</code>
            </dd>
            <dt>Solved</dt>
            <dd>{selected.solved}</dd>
            <dt>Signed in on</dt>
            <dd>{selected.devices === 1 ? '1 device' : `${selected.devices} devices`}</dd>
            <dt>Since</dt>
            <dd>{new Date(selected.invitedAt ?? selected.createdAt).toLocaleDateString()}</dd>
          </dl>
        )}

        {selected && (
          <p className="small muted">
            The id is what their solves name them by, so it does not follow the name. Renaming is
            safe; it changes a label and nothing else.
          </p>
        )}
      </aside>
    </div>
  );
}
