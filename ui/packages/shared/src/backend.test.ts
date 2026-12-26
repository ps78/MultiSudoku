import { describe, expect, it } from 'vitest';
import { describeBackend } from './backend';
import type { Health } from './types';

/** A health answer from a host running in the named environment. */
function host(environment?: string): Health {
  return { status: 'ok', signIn: 'code', environment };
}

/**
 * What the badge says about which backend answered.
 *
 * The rule is small and the consequence of getting it wrong is large in both directions: a badge
 * that never appears leaves somebody editing the Pi's store believing it is theirs, and one that
 * appears against the Pi teaches everybody to ignore it.
 */
describe('saying which backend answered', () => {
  it('says nothing about the deployment', () => {
    // docker-compose.yml pins ASPNETCORE_ENVIRONMENT to Production, so this is the Pi
    expect(describeBackend(host('Production'))).toBeNull();
  });

  it('badges a host somebody started by hand', () => {
    const note = describeBackend(host('Development'));

    expect(note?.text).toBe('local');
    expect(note?.title).toContain('Not the Pi');
  });

  it('names any other environment rather than guessing at it', () => {
    // Nothing runs in one today. Calling it "local" would be a claim about where the host is, and
    // the only thing actually known is what it calls itself.
    expect(describeBackend(host('Staging'))?.text).toBe('staging');
    expect(describeBackend(host('Staging'))?.title).toContain('Staging');
  });

  it('says nothing when the host did not say', () => {
    // A backend built before this was reported answers without the field. Crying wolf against the
    // real Pi because it is running last week's code is the one failure worth avoiding hardest.
    expect(describeBackend(host(undefined))).toBeNull();
    expect(describeBackend(null)).toBeNull();
  });
});
