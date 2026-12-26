/**
 * jsdom implements MouseEvent but not PointerEvent, and the board and the number pad both listen
 * for pointer events — they are what lets a key act as it goes down rather than on the click. React only
 * dispatches on the event's type, so a MouseEvent under the right name behaves identically for
 * everything the player does with it.
 */
if (typeof window.PointerEvent === 'undefined') {
  class PointerEventPolyfill extends MouseEvent {
    readonly pointerId: number;
    readonly pointerType: string;

    constructor(type: string, params: PointerEventInit = {}) {
      super(type, params);
      this.pointerId = params.pointerId ?? 1;
      this.pointerType = params.pointerType ?? 'mouse';
    }
  }

  window.PointerEvent = PointerEventPolyfill as unknown as typeof PointerEvent;
  globalThis.PointerEvent = window.PointerEvent;
}

/**
 * jsdom has no canvas, and says so by writing a "not implemented" stack trace to the console rather
 * than by throwing — so a `try` round the call catches nothing and the noise lands in the test
 * output anyway. Stubbed to say plainly what jsdom means: there is no 2d context here.
 *
 * The only thing that asks for one is the display over a finished board, which already treats a
 * missing context as "do not animate" — decoration that throws is worse than decoration that does
 * not appear. This is what lets the tests prove that without six stack traces a run.
 */
HTMLCanvasElement.prototype.getContext = (() => null) as HTMLCanvasElement['getContext'];
