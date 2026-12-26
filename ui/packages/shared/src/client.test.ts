import { describe, expect, it } from 'vitest';
import { ApiClient, ApiError } from './client';
import type { CoopEvent } from './types';

/**
 * Following a game together: server-sent events, read through `fetch` so that the request can carry
 * the headers everything else does.
 *
 * The parsing is the part worth pinning. A network hands a stream over in whatever pieces it likes,
 * so an event can arrive split across two reads, two events can arrive in one, and the comments the
 * server keeps the connection alive with arrive between them all.
 */

/** A response whose body is handed over in exactly these pieces. */
function streamOf(pieces: string[]): Response {
  const encoder = new TextEncoder();

  return new Response(
    new ReadableStream<Uint8Array>({
      start(controller) {
        for (const piece of pieces) controller.enqueue(encoder.encode(piece));
        controller.close();
      },
    }),
    { status: 200, headers: { 'Content-Type': 'text/event-stream' } },
  );
}

function clientAnswering(response: Response, seen: { url?: string; init?: RequestInit } = {}) {
  return new ApiClient({
    fetch: (async (input: RequestInfo | URL, init?: RequestInit) => {
      seen.url = String(input);
      seen.init = init;
      return response;
    }) as typeof fetch,
  });
}

const snapshot = { kind: 'snapshot', status: { version: 1 } };
const change = { kind: 'change', by: 'friend', cells: [{ id: 3, value: '2', marks: '' }], status: { version: 2 } };

describe('following a game together', () => {
  it('hands over every event, whatever pieces the stream arrives in', async () => {
    const whole = `: connected\n\ndata: ${JSON.stringify(snapshot)}\n\n: still here\n\ndata: ${JSON.stringify(change)}\n\n`;

    // cut through the middle of the first event's JSON, and through the blank line after it
    const cut = whole.indexOf('version') + 3;
    const pieces = [whole.slice(0, cut), whole.slice(cut, cut + 40), whole.slice(cut + 40)];

    const events: CoopEvent[] = [];
    await clientAnswering(streamOf(pieces)).followCoop('player', 'g1', (e) => events.push(e), new AbortController().signal);

    expect(events).toEqual([snapshot, change]);
  });

  it('reads a stream that ends its lines the Windows way', async () => {
    const events: CoopEvent[] = [];

    await clientAnswering(streamOf([`data: ${JSON.stringify(snapshot)}\r\n\r\n`]))
      .followCoop('player', 'g1', (e) => events.push(e), new AbortController().signal);

    expect(events).toEqual([snapshot]);
  });

  it('asks for the game’s events, as the player, with the signal it was given', async () => {
    const seen: { url?: string; init?: RequestInit } = {};
    const client = clientAnswering(streamOf([]), seen);
    const controller = new AbortController();
    client.playerId = 'player';

    await client.followCoop('player', 'g 1', () => undefined, controller.signal);

    expect(seen.url).toBe('/api/players/player/coop/g%201/events');
    expect((seen.init?.headers as Record<string, string>)['X-Player']).toBe('player');
    expect(seen.init?.signal).toBe(controller.signal);
  });

  it('says why when the stream is refused', async () => {
    const refused = new Response(JSON.stringify({ title: 'Not found', detail: 'No game together.' }), {
      status: 404,
      headers: { 'Content-Type': 'application/problem+json' },
    });

    const following = clientAnswering(refused).followCoop('player', 'g1', () => undefined, new AbortController().signal);

    await expect(following).rejects.toBeInstanceOf(ApiError);
    await expect(following).rejects.toMatchObject({ status: 404, message: 'No game together.' });
  });
});
