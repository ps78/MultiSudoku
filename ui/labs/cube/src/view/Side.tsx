import { memo } from 'react';
import { formatDuration } from '@multisudoku/shared';
import { AXIS_NAMES, B, coordsOf, type Geometry } from '../model/geometry';
import { TIER_BLURBS, TIER_COUNT, TIER_NAMES, type Move, type Tier } from '../model/moves';
import type { Playtest } from '../model/playtest';
import type { MistakeRule } from '../model/game';
import type { AutoFill } from '../model/autofill';
import { litMoves, type Derived, type HelpLevel } from './derive';

// ---- naming things ------------------------------------------------------------------------------

export function cellName(geo: Geometry, cell: number): string {
  const [x, y, z] = coordsOf(geo, cell);
  return `(x ${x + 1}, y ${y + 1}, z ${z + 1})`;
}

export function houseName(geo: Geometry, h: number): string {
  const house = geo.houses[h]!;
  const p = coordsOf(geo, house.cells[0]!);
  if (house.kind === 'line') {
    const axis = house.axis!;
    const others = [0, 1, 2].filter((a) => a !== axis).map((a) => `${AXIS_NAMES[a]} ${p[a]! + 1}`);
    return `the ${AXIS_NAMES[axis]}-line at ${others.join(', ')}`;
  }
  const slice = geo.slices[house.slices[0]!]!;
  const r = Math.floor(p[slice.rowAxis]! / 3) + 1;
  const c = Math.floor(p[slice.colAxis]! / 3) + 1;
  return `box ${r}·${c} of ${AXIS_NAMES[slice.axis]} ${slice.at + 1}`;
}

/** `the sub-cube x 4–6 · y 1–3 · z 7–9`. */
export function subcubeName(geo: Geometry, index: number): string {
  const at = geo.subcubes[index]!.at;
  return `the sub-cube ${at.map((b, a) => `${AXIS_NAMES[a]} ${b * B + 1}–${b * B + B}`).join(' · ')}`;
}

const list = (digits: readonly number[]) =>
  digits.length <= 1 ? String(digits[0] ?? '') : `${digits.slice(0, -1).join(', ')} and ${digits[digits.length - 1]}`;

/**
 * A move in words, for the hint card. `closeUp` is the sentence that sends the player to where the
 * sub-cube rule is drawn, which is a tab in the planes view and a view of its own in Space.
 */
export function describe(geo: Geometry, m: Move, closeUp = 'The sub-cube tab shows them.'): string {
  const d = m.digits[0]!;
  const [h0, h1] = m.houses;
  switch (m.technique) {
    case 'Full house':
      return `${cap(houseName(geo, h0!))} has one empty cell left, ${cellName(geo, m.place!.cell)}, and it takes the missing ${d}.`;
    case 'Cross-hatching':
      return `In ${houseName(geo, h0!)}, ${d} has one place left: ${cellName(geo, m.place!.cell)}. The lens on ${d} shows it.`;
    case 'Hidden single':
      return `On ${houseName(geo, h0!)}, ${d} has one place left: ${cellName(geo, m.place!.cell)}.`;
    case 'Naked single':
      return `Every digit but ${d} is already among the 36 peers of ${cellName(geo, m.place!.cell)}.`;
    case 'Block-line interaction':
      return `In ${houseName(geo, h0!)}, every place for ${d} is on ${houseName(geo, h1!)} — so ${d} goes from the rest of that line.`;
    case 'Line-block interaction':
      return `On ${houseName(geo, h1!)}, every place for ${d} is in ${houseName(geo, h0!)} — so ${d} goes from the rest of that box.`;
    case 'Naked pair':
    case 'Naked triple':
      return `${m.cells.length} cells of ${houseName(geo, h0!)} hold only ${list(m.digits)} between them, so those digits go from every other cell they all see.`;
    case 'Hidden pair':
    case 'Hidden triple':
      return `In ${houseName(geo, h0!)}, ${list(m.digits)} fit in only ${m.cells.length} cells — so nothing else can go in those.`;
    case 'Sub-cube': {
      const rule = `${d} sits in ${subcubeName(geo, m.subcube!)} three times, once in every layer along each axis`;
      if (m.place) {
        return `${cap(rule)}. Of the ways that can still happen, every one puts a ${d} at ${cellName(geo, m.place.cell)}. ${closeUp}`;
      }
      const targets = m.eliminate.map((e) => cellName(geo, e.cell));
      const them = targets.length === 1 ? targets[0]! : `${targets.length} of its cells`;
      return `${cap(rule)} — and no way that can still happen uses ${them}, so ${d} goes from ${targets.length === 1 ? 'it' : 'them'}. ${closeUp}`;
    }
  }
}

const cap = (s: string) => s.charAt(0).toUpperCase() + s.slice(1);

// ---- the legend ---------------------------------------------------------------------------------

/**
 * What the colours mean, and how many moves of each there are right now. A colour is a button: it
 * takes the selection to the nearest slice with a move of that kind.
 */
export const Legend = memo(function Legend({
  derived,
  help,
  subcubes,
  onTier,
}: {
  derived: Derived;
  help: HelpLevel;
  /** Whether the shape has sub-cubes at all: the surface has no inside. */
  subcubes: boolean;
  onTier: (tier: Tier) => void;
}) {
  const counts = Array.from({ length: TIER_COUNT }, () => 0);
  for (const m of litMoves(derived)) counts[m.tier]!++;
  const keyed = derived.keys !== null;
  return (
    <section className="legend" aria-label="Move colours">
      <h2>
        {keyed ? 'Key moves' : 'Moves on offer'}{' '}
        <span className="legend-total">
          {keyed
            ? derived.keys!.length > 0
              ? `${derived.keys!.length} of ${derived.moves.length} deductions`
              : `none of ${derived.moves.length}: strike two together`
            : `${derived.ready} cells ready`}
        </span>
      </h2>
      {TIER_NAMES.map((name, tier) => (tier === 5 && !subcubes ? null : (
        <button
          key={name}
          type="button"
          className={`legend-row ${counts[tier] ? '' : 'none'}`}
          disabled={!counts[tier] || help === 'off'}
          onClick={() => onTier(tier as Tier)}
          title={`${name}: ${TIER_BLURBS[tier]}. Click to go to a slice with one.`}
        >
          <span className={`tier-dot tier-${tier}`} />
          <span className="legend-name">{name}</span>
          <span className="legend-count">{counts[tier]}</span>
        </button>
      )))}
    </section>
  );
});

// ---- the hint -----------------------------------------------------------------------------------

export function HintCard({
  geo,
  hint,
  onApply,
  onClose,
}: {
  geo: Geometry;
  hint: Move;
  onApply: () => void;
  onClose: () => void;
}) {
  return (
    <section className={`hint-card tier-edge-${hint.tier}`} aria-live="polite">
      <header>
        <span className={`tier-dot tier-${hint.tier}`} />
        <strong>{hint.technique}</strong>
        <button type="button" className="close" aria-label="Put the hint away" onClick={onClose}>
          ×
        </button>
      </header>
      <p>{describe(geo, hint)}</p>
      <button type="button" className="apply" onClick={onApply}>
        {hint.place ? `Write in ${hint.place.digit}` : `Strike ${hint.eliminate.length} candidate${hint.eliminate.length === 1 ? '' : 's'}`}
      </button>
    </section>
  );
}

// ---- settings -----------------------------------------------------------------------------------

export const HELP_LEVELS: { id: HelpLevel; name: string; blurb: string }[] = [
  { id: 'off', name: 'Off', blurb: 'no colours: find everything yourself' },
  { id: 'slices', name: 'Slices', blurb: 'light the slices that hold a move' },
  { id: 'houses', name: 'Houses', blurb: 'and tint the lines and boxes it is in' },
  { id: 'cells', name: 'Cells', blurb: 'and ring the cells it writes in or strikes from' },
];

export const AUTO_FILLS: { id: AutoFill; name: string; blurb: string }[] = [
  { id: 'off', name: 'Off', blurb: 'every cell is yours' },
  { id: 'chains', name: 'Chains', blurb: 'fill the houses a move leaves with one hole, and the ones those leave' },
  { id: 'singles', name: 'Singles', blurb: 'fill every single, everywhere, in waves: you make only the moves that set it going again' },
];

export const SettingsPanel = memo(function SettingsPanel({
  help,
  candidates,
  mistakes,
  autofill,
  autofillLocked,
  sound,
  onHelp,
  onCandidates,
  onMistakes,
  onAutofill,
  onSound,
}: {
  help: HelpLevel;
  candidates: boolean;
  mistakes: MistakeRule;
  autofill: AutoFill;
  /** A key-move puzzle fills every single whatever the setting says. */
  autofillLocked: boolean;
  sound: boolean;
  onHelp: (h: HelpLevel) => void;
  onCandidates: (on: boolean) => void;
  onMistakes: (rule: MistakeRule) => void;
  onAutofill: (fill: AutoFill) => void;
  onSound: (on: boolean) => void;
}) {
  return (
    <section className="settings">
      <h2>Help</h2>
      <div className="help-levels" role="radiogroup" aria-label="How much the board shows">
        {HELP_LEVELS.map((h) => (
          <button
            key={h.id}
            type="button"
            role="radio"
            aria-checked={help === h.id}
            className={help === h.id ? 'on' : ''}
            onClick={() => onHelp(h.id)}
            title={h.blurb}
          >
            {h.name}
          </button>
        ))}
      </div>
      <p className="help-blurb">{HELP_LEVELS.find((h) => h.id === help)!.blurb}</p>
      <label className="check">
        <input type="checkbox" checked={candidates} onChange={(e) => onCandidates(e.target.checked)} /> Show candidates <kbd>C</kbd>
      </label>
      <h2>Auto-fill</h2>
      <div className="help-levels" role="radiogroup" aria-label="What the board fills by itself">
        {AUTO_FILLS.map((a) => (
          <button
            key={a.id}
            type="button"
            role="radio"
            aria-checked={autofill === a.id}
            className={autofill === a.id ? 'on' : ''}
            disabled={autofillLocked}
            onClick={() => onAutofill(a.id)}
            title={a.blurb}
          >
            {a.name}
          </button>
        ))}
      </div>
      <p className="help-blurb">
        {autofillLocked ? 'A key-move cube fills every single by itself: that is what it is made for.' : AUTO_FILLS.find((a) => a.id === autofill)!.blurb}
      </p>
      <label className="check">
        <input type="checkbox" checked={mistakes === 'bounce'} onChange={(e) => onMistakes(e.target.checked ? 'bounce' : 'allow')} />{' '}
        Bounce wrong digits
      </label>
      <label className="check">
        <input type="checkbox" checked={sound} onChange={(e) => onSound(e.target.checked)} /> Sound
      </label>
    </section>
  );
});

// ---- the playtest record ------------------------------------------------------------------------

export const PlaytestPanel = memo(function PlaytestPanel({ stats, onCopy }: { stats: Playtest; onCopy: () => void }) {
  const secs = (ms: number | null) => (ms === null ? '–' : ms < 60_000 ? `${(ms / 1000).toFixed(1)} s` : formatDuration(ms));
  return (
    <details className="playtest">
      <summary>Playtest record</summary>
      <dl>
        <dt>Placements · auto-filled</dt>
        <dd>
          {stats.placements} · {stats.chained}
        </dd>
        <dt>Key moves · strikes</dt>
        <dd>
          {stats.keyMoves} · {stats.strikes}
        </dd>
        <dt>Time per key move</dt>
        <dd>{secs(stats.meanMsPerKeyMove)}</dd>
        <dt>First placement after</dt>
        <dd>{secs(stats.firstPlacementMs)}</dd>
        <dt>Time per placement</dt>
        <dd>{secs(stats.meanMsPerPlacement)}</dd>
        <dt>Longest wait</dt>
        <dd>
          {secs(stats.longestWaitMs)}
          {stats.longestWaitEndedAt !== null && <small> (ended at {formatDuration(stats.longestWaitEndedAt)})</small>}
        </dd>
        <dt>Mistakes · hints · undos</dt>
        <dd>
          {stats.mistakes} · {stats.hints} · {stats.undos}
        </dd>
      </dl>
      <div className="by-tier">
        {stats.byTier.map((n, tier) => (
          <span key={tier} title={tier < TIER_COUNT ? TIER_NAMES[tier] : 'none the board showed'}>
            <span className={`tier-dot tier-${tier < TIER_COUNT ? tier : 'x'}`} />
            {n}
          </span>
        ))}
      </div>
      <button type="button" onClick={onCopy}>
        Copy the log as JSON
      </button>
    </details>
  );
});
