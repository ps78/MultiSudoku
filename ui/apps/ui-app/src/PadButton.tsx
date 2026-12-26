export interface PadButtonProps {
  symbol: string;
  disabled?: boolean;
  /**
   * The colour this symbol is drawn in, when the board is showing colours rather than glyphs.
   *
   * The key keeps its character alongside the swatch, which is what makes the pad the legend the
   * keyboard needs: colour mode takes the glyphs off the board, and without something saying that
   * `4` is the green one, typing is guesswork.
   */
  color?: string | null;
  /**
   * Whether every place for this symbol on the board is filled. The key is set back but still
   * answers: a value written over another, or a mark, is still something somebody may want.
   */
  done?: boolean;
  /** The key going down. What that means — a value or a mark — is Marks mode's to say. */
  onPress: (symbol: string) => void;
}

/**
 * A number-pad key that acts as it goes down, the way a key on a keyboard does.
 *
 * It used to wait for the finger to lift, because a press held long enough wrote a mark instead
 * and only the release could tell a tap from a hold. Nobody used the hold — Marks mode is how
 * marks are written — and waiting for the release was also what the key's sound waited for, so the
 * hold went: a value now goes in, and is heard, the moment the key is pressed.
 *
 * Safe to do on the way down because nothing on the board screen scrolls, so a finger landing on the
 * pad cannot be the start of a swipe that the browser would otherwise have taken back.
 */
export function PadButton({ symbol, disabled, color, done = false, onPress }: PadButtonProps) {
  return (
    <button
      type="button"
      className={`padkey${color ? ' coloured' : ''}${done ? ' done' : ''}`}
      disabled={disabled}
      // What a key sounds like depends on what it did — a value or a mark, going in or coming out —
      // and only the board knows that, so the board plays it. The click a browser sends after the
      // pointer events would otherwise tick on top.
      data-sound="none"
      onPointerDown={(event) => {
        // the main button only: a right click is asking for a menu, not a digit
        if (!disabled && event.button === 0) onPress(symbol);
      }}
      // A long press on a phone would otherwise select the label or offer to copy it.
      onContextMenu={(event) => event.preventDefault()}
    >
      {color && <span className="padswatch" style={{ background: color }} />}
      <span className="padlabel">{symbol}</span>
    </button>
  );
}
