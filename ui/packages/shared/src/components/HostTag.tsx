import { useEffect } from 'react';
import { askBackend, describeBackend, useBackend } from '../backend';

/**
 * Which backend this is, when it is not the published one.
 *
 * Self-contained: drop it in a bar in either app and it asks the host what it is, unless something
 * else already has. The player already reads `/api/health` before it renders anything — it needs
 * `signIn` to know which way in to offer — and hands the answer over, so only the builder's copy
 * costs a request.
 *
 * In a bar rather than floating in a corner, because every corner of both apps is already a
 * control: the player's header ends are the back button and the menu, the foot of its board screen
 * is five actions, and the builder's toolbar runs the width of the window. Beside the title it is
 * out of the way, it is on every screen — including the player's sign-in one, which is exactly
 * where somebody first notices they are pointed somewhere unexpected — and it never covers
 * anything.
 *
 * Nothing at all against the Pi. A marker that is present most of the time is furniture, and
 * furniture is not read.
 *
 * Both stylesheets carry `.hosttag` and `.hostdot`, and the `--host-*` custom properties they are
 * drawn from, in the same way and for the same reason both carry `.theme-toggle`.
 */
export function HostTag() {
  const health = useBackend();

  useEffect(askBackend, []);

  const note = describeBackend(health);

  if (!note) return null;

  return (
    <span className="hosttag" title={note.title}>
      <span className="hostdot" aria-hidden="true" />
      {note.text}
    </span>
  );
}
