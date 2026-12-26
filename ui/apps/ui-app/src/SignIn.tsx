import { useRef, useState } from 'react';
import { ApiError, HostTag, ThemeToggle, api, type Player, type Theme } from '@multisudoku/shared';

interface SignInProps {
  theme: Theme;
  /** Called once the session exists, with whoever it turned out to belong to. */
  onSignedIn: (player: Player) => void;
}

/**
 * Two screens: an address, then the six digits sent to it.
 *
 * There is no password anywhere in this, and no account to create. Receiving mail at the address is
 * the proof, which is the only thing the address is being used to claim — so there is nothing to
 * store, nothing to reset, and nothing that can have been reused somewhere that was breached.
 *
 * Asking for a code always says the same thing back, whether the address plays here, was never
 * invited, or has asked five times in the last minute. That is deliberate and it is why this screen
 * cannot tell the player anything more useful than "if that address plays here, a code is on its
 * way": an endpoint that distinguished them would be a way to find out who plays here by typing
 * addresses at it. The honest phrasing is the conditional one, and it is worth not smoothing it
 * into something that sounds more certain than it is.
 */
export function SignIn({ theme, onSignedIn }: SignInProps) {
  const [email, setEmail] = useState('');
  const [code, setCode] = useState('');
  const [sent, setSent] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  // Moved to by hand after the code is sent and after a wrong one, because on a phone the next
  // thing to do is type, and having to reach for the field first is a small papercut on the screen
  // people will see most often.
  const codeField = useRef<HTMLInputElement>(null);

  const askForCode = async (event: React.FormEvent) => {
    event.preventDefault();
    if (busy) return;

    setBusy(true);
    setError(null);

    try {
      await api.requestCode({ email });
      setSent(true);
      setCode('');
      // after the render that shows the field
      window.setTimeout(() => codeField.current?.focus(), 0);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  const offerCode = async (event: React.FormEvent) => {
    event.preventDefault();
    if (busy) return;

    setBusy(true);
    setError(null);

    try {
      // The device label is a guess made by the server from the user agent, and only ever shown
      // back to the person it belongs to so they can tell which row is the tablet.
      const session = await api.verify({ email, code });
      onSignedIn(session.player);
    } catch (err) {
      setError(err instanceof ApiError ? err.message : String(err));
      setCode('');
      codeField.current?.focus();
    } finally {
      setBusy(false);
    }
  };

  const startOver = () => {
    setSent(false);
    setCode('');
    setError(null);
  };

  return (
    <div className="app signin">
      <header className="bar">
        <span className="title">MultiSudoku</span>
        <HostTag />
        <ThemeToggle preference={theme.preference} resolved={theme.resolved} onCycle={theme.cycle} />
      </header>

      <div className="scroll">
        {!sent ? (
          <form className="signin-form" onSubmit={askForCode}>
            <h2>Sign in</h2>
            <p className="lede">
              Your address is how your solves find you again on another device. No password — we
              send you a code.
            </p>

            <label>
              <span className="muted">Email address</span>
              <input
                type="email"
                inputMode="email"
                autoComplete="email"
                autoFocus
                required
                value={email}
                aria-label="Email address"
                onChange={(e) => setEmail(e.target.value)}
              />
            </label>

            {error && <p className="banner error">{error}</p>}

            <button type="submit" className="primary" disabled={busy || email.length === 0}>
              {busy ? 'Sending…' : 'Send me a code'}
            </button>
          </form>
        ) : (
          <form className="signin-form" onSubmit={offerCode}>
            <h2>Check your mail</h2>
            <p className="lede">
              If <strong>{email}</strong> plays here, a six-digit code is on its way. It is good for
              ten minutes.
            </p>

            <label>
              <span className="muted">Code</span>
              <input
                ref={codeField}
                type="text"
                inputMode="numeric"
                autoComplete="one-time-code"
                pattern="[0-9]*"
                maxLength={6}
                required
                value={code}
                aria-label="Code"
                onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
              />
            </label>

            {error && <p className="banner error">{error}</p>}

            <button type="submit" className="primary" disabled={busy || code.length < 6}>
              {busy ? 'Checking…' : 'Sign in'}
            </button>

            <button type="button" className="link" onClick={startOver}>
              Use a different address
            </button>
          </form>
        )}
      </div>
    </div>
  );
}
