import { useState } from 'react';
import { navigate, type Theme, type ThemePreference } from '@multisudoku/shared';
import { AppBar } from './Chrome';
import { BACKGROUNDS, applyBackground, readBackground, storeBackground } from './background';
import { ChevronIcon, TickIcon } from './Icons';
import type { KnownTechniques, Toggle } from './preferences';
import { playSound } from './sound';
import { BUILD_ID, type UpdateState } from './update';

interface SettingsProps {
  theme: Theme;
  playerName: string;
  /** Whether placing a value rubs that symbol out of the marks it has just ruled out. */
  autoClearMarks: Toggle;
  /** Whether the app makes any sound at all. */
  soundEffects: Toggle;
  /** What the player says they can solve with, which is what the board's mark is measured against. */
  known: KnownTechniques;
  /** Where the update check has got to, and the two things that can be done about it. */
  update: { state: UpdateState; check: () => Promise<UpdateState>; apply: () => void };
}

const THEMES: { value: ThemePreference; name: string }[] = [
  { value: 'system', name: 'System' },
  { value: 'light', name: 'Light' },
  { value: 'dark', name: 'Dark' },
];

/**
 * How the app looks, sounds and behaves: the picture behind it, light or dark, whether it makes a
 * sound, and what entering a value does to the marks around it.
 *
 * Both were reachable before — the theme from a button repeated in every header, the background not
 * at all — and putting them here is what freed the right-hand end of every bar for the menu. A
 * toggle that cycles through three states is a fine thing to have in a bar and a poor way to *see*
 * what the three states are, which is what a settings screen is for.
 *
 * The background is applied the moment it is tapped rather than on a Save, because the whole screen
 * is behind the thing being chosen: the preview is the app.
 */
export function Settings({
  theme,
  playerName,
  autoClearMarks,
  soundEffects,
  known,
  update,
}: SettingsProps) {
  const [background, setBackground] = useState(readBackground);

  // Said only after somebody has asked, so the screen does not open with a verdict nobody wanted.
  const [asked, setAsked] = useState(false);

  const choose = (id: string) => {
    applyBackground(id);
    storeBackground(id);
    setBackground(id);
  };

  return (
    <div className="app">
      <AppBar title="Settings" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        {/* The pictures and nothing else: a name under each said less than the picture above it
            did. The name stays as the button's label, for a screen reader and a pointer. */}
        <h2 className="section-head">Background</h2>
        <div className="swatches">
          {BACKGROUNDS.map((option) => (
            <button
              key={option.id}
              className={background === option.id ? 'swatch-tile chosen' : 'swatch-tile'}
              aria-pressed={background === option.id}
              // one picture out of several rather than on-or-off, so a plain click, not a switch's
              data-sound="click"
              aria-label={option.name}
              title={option.name}
              onClick={() => choose(option.id)}
            >
              <span
                className={option.url ? 'swatch-art' : 'swatch-art plain'}
                style={option.url ? { backgroundImage: `url("${option.url}")` } : undefined}
              >
                {background === option.id && (
                  <span className="swatch-mark">
                    <TickIcon size={16} weight={3} />
                  </span>
                )}
              </span>
            </button>
          ))}
        </div>

        {/* Three words side by side, as one control: they are three answers to one question, and
            each used to be a card with a line under it saying what its own name already said. */}
        <h2 className="section-head">Theme</h2>
        <div className="segmented theme-choice" role="group" aria-label="Theme">
          {THEMES.map((option) => (
            <button
              key={option.value}
              className={theme.preference === option.value ? 'on' : undefined}
              aria-pressed={theme.preference === option.value}
              data-sound="click"
              onClick={() => theme.setPreference(option.value)}
            >
              {option.name}
            </button>
          ))}
        </div>

        {/*
          One switch for every sound, rather than one per kind: the sounds are quiet enough that the
          real question is only ever "sound or silence", and that is the question a phone on a
          train asks.

          Its own sound rather than the one every switch gets by itself. That one is played before
          the click is handled, which is while sound is still off when this is being turned on —
          and turning it on is exactly the moment somebody wants to hear something.
        */}
        <h2 className="section-head">Sound</h2>
        <ul className="cards">
          <li>
            <button
              className={soundEffects.on ? 'card chosen' : 'card'}
              aria-pressed={soundEffects.on}
              data-sound="none"
              onClick={() => {
                soundEffects.set(!soundEffects.on);
                if (!soundEffects.on) playSound('switchOn');
              }}
            >
              <span className="card-text">
                <span className="card-name">Sound effects</span>
                <span className="card-blurb">
                  Clicks, pencil and pen, the verdict of a check, and fireworks at the finish
                </span>
              </span>
              {soundEffects.on && (
                <span className="card-done">
                  <TickIcon size={16} />
                </span>
              )}
            </button>
          </li>
        </ul>

        {/*
          Playing rather than looking, which is why it is under a heading of its own rather than a
          fourth choice beside the three above. A switch rather than two cards: unlike the theme and
          the background, this has exactly two states and neither of them needs describing beyond
          the sentence already under it.
        */}
        <h2 className="section-head">Playing</h2>
        <ul className="cards">
          <li>
            <button
              className={autoClearMarks.on ? 'card chosen' : 'card'}
              aria-pressed={autoClearMarks.on}
              title="When you set a value in a cell, this clears marks of that candidate in all cells of the same block/row/column"
              onClick={() => autoClearMarks.set(!autoClearMarks.on)}
            >
              <span className="card-text">
                <span className="card-name">Auto clear marks</span>
                <span className="card-blurb">
                  Setting a value rubs that symbol out of the marks in its block, row and column
                </span>
              </span>
              {autoClearMarks.on && (
                <span className="card-done">
                  <TickIcon size={16} />
                </span>
              )}
            </button>
          </li>
        </ul>

        {/*
          A screen of its own rather than a list here: there are getting on for forty techniques,
          and a settings page that was mostly one checklist would bury the three settings above it.
          The line says how many are ticked, because "none" and "most of them" mean very different
          things for what the board will mark.
        */}
        <ul className="cards">
          <li>
            <button className="card" onClick={() => navigate('settings/techniques')}>
              <span className="card-text">
                <span className="card-name">Techniques you know</span>
                <span className="card-blurb">
                  {known.names.size === 0
                    ? 'Nothing ticked — no puzzle is marked as within reach'
                    : `${known.names.size} ticked. A puzzle needing only these is marked on the board`}
                </span>
              </span>
              <ChevronIcon size={18} />
            </button>
          </li>
        </ul>

        {/*
          The app checks by itself — when it starts, and every time it comes back to the front — and
          takes a new version there and then if no puzzle is open. This is here for the times that is
          not enough: an installed app on a phone can sit on one version for as long as the system
          keeps it in memory, and "is this the current one?" is otherwise a question with no way to
          ask it.
        */}
        <h2 className="section-head">Version</h2>
        <div className="pad-in version">
          <p className="muted">
            This copy was built <strong>{BUILD_ID}</strong>.
          </p>

          {update.state === 'ready' ? (
            <button className="wide-button primary" onClick={update.apply}>
              A new version is ready — install it
            </button>
          ) : (
            <button
              className="wide-button"
              disabled={update.state === 'checking'}
              onClick={() => {
                setAsked(true);
                void update.check();
              }}
            >
              {update.state === 'checking' ? 'Checking…' : 'Check for updates'}
            </button>
          )}

          {asked && update.state === 'current' && (
            <p className="muted">This is the newest version, or the server could not be reached.</p>
          )}
        </div>
      </div>
    </div>
  );
}
