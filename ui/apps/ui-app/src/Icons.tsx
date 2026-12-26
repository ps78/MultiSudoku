/**
 * The glyphs the app is signposted with.
 *
 * Drawn here as inline SVG rather than pulled from an icon font or a package, for the same reason
 * the app icons are drawn by a script: a dependency for nine shapes is a dependency, and a font
 * would arrive after first paint and reflow the home screen the moment it did.
 *
 * Every one of them is a 24-unit square using `currentColor` and no fill, so a glyph takes the
 * colour and the size of whatever it is put inside. `strokeWidth` is on the group rather than on
 * each path, which is what keeps them looking like one set.
 */

interface IconProps {
  /** Edge length in pixels. The tiles ask for something big; a bar asks for 20. */
  size?: number;
  /** Overrides the stroke weight, for the few places a glyph is drawn very large or very small. */
  weight?: number;
}

function Glyph({ size = 24, weight = 1.6, children }: IconProps & { children: React.ReactNode }) {
  return (
    <svg
      className="icon-glyph"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={weight}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      {children}
    </svg>
  );
}

/** The menu. Three lines, which is the one icon nobody has to be taught. */
export function MenuIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M4 7h16M4 12h16M4 17h16" />
    </Glyph>
  );
}

/** Back. Points the way the screen will move rather than the way you came from. */
export function BackIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M15 5l-7 7 7 7" />
    </Glyph>
  );
}

export function ChevronIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M9 5l7 7-7 7" />
    </Glyph>
  );
}

/** A day of the calendar: the page, with one day marked. */
export function DailyIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <rect x="3" y="5" width="18" height="16" rx="2.5" />
      <path d="M3 10h18M8 3v4M16 3v4" />
      <rect x="10" y="13" width="4" height="4" rx="1" fill="currentColor" stroke="none" />
    </Glyph>
  );
}

/** A week of it: the same page, with a row marked rather than a square. */
export function WeeklyIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <rect x="3" y="5" width="18" height="16" rx="2.5" />
      <path d="M3 10h18M8 3v4M16 3v4" />
      <rect x="6" y="13" width="12" height="4" rx="1.4" fill="currentColor" stroke="none" />
    </Glyph>
  );
}

/**
 * A month of it: the same page again, with a block rather than a row.
 *
 * The three calendars are one progression — a square, a row, a block — so they read as three sizes
 * of the same thing rather than as three unrelated pictures. At tile size that is the only
 * difference a glance registers, and it is the right one.
 */
export function MonthlyIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <rect x="3" y="5" width="18" height="16" rx="2.5" />
      <path d="M3 10h18M8 3v4M16 3v4" />
      <rect x="6" y="12.5" width="12" height="6" rx="1.4" fill="currentColor" stroke="none" />
    </Glyph>
  );
}

/** Surprise me: a die, mid-throw. Five pips, because a die with none reads as a box. */
export function SurpriseIcon({ size = 24, weight = 1.6 }: IconProps) {
  return (
    <svg
      className="icon-glyph"
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth={weight}
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <rect x="3.5" y="3.5" width="17" height="17" rx="4" transform="rotate(-8 12 12)" />
      <g fill="currentColor" stroke="none">
        <circle cx="8.4" cy="8.8" r="1.35" />
        <circle cx="15.6" cy="7.8" r="1.35" />
        <circle cx="12" cy="12.2" r="1.35" />
        <circle cx="8.9" cy="15.6" r="1.35" />
        <circle cx="16.1" cy="14.6" r="1.35" />
      </g>
    </svg>
  );
}

/** Carry on: the play triangle inside the circular arrow of "where you were". */
export function ResumeIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M21 12a9 9 0 1 1-2.64-6.36" />
      <path d="M21 3v5h-5" />
      <path d="M10 9.2l5 2.8-5 2.8z" fill="currentColor" stroke="none" />
    </Glyph>
  );
}

/** Learn: an open book. */
export function LearnIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M12 6.5C10.5 5.2 8.4 4.6 4 4.6v13c4.4 0 6.5.6 8 1.9 1.5-1.3 3.6-1.9 8-1.9v-13c-4.4 0-6.5.6-8 1.9z" />
      <path d="M12 6.5v12.9" />
    </Glyph>
  );
}

/** Practice: a target, because every board has one thing on it to find. */
export function PracticeIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <circle cx="12" cy="12" r="8" />
      <circle cx="12" cy="12" r="4" />
      <path d="M12 2v4M12 18v4M2 12h4M18 12h4" />
    </Glyph>
  );
}

/** Scan: a grid in the corners of a viewfinder. */
export function ScanIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M3 8V5a2 2 0 0 1 2-2h3M16 3h3a2 2 0 0 1 2 2v3M21 16v3a2 2 0 0 1-2 2h-3M8 21H5a2 2 0 0 1-2-2v-3" />
      <path d="M7 7h10v10H7zM10.3 7v10M13.7 7v10M7 10.3h10M7 13.7h10" />
    </Glyph>
  );
}

/** The cube lab: a cube seen from a corner, as the lab's own icon draws it. */
export function CubeIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M12 2.6 20.4 7.3v9.4L12 21.4l-8.4-4.7V7.3z" />
      <path d="M12 12l8.4-4.7M12 12v9.4M12 12 3.6 7.3" />
    </Glyph>
  );
}

/** Statistics: three bars, shortest first, because that is what growth looks like. */
export function StatsIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M4 20V14M10 20V9M16 20V12M22 20V5" />
    </Glyph>
  );
}

/** Settings: the cog, simplified to six teeth so it survives being drawn at 20 pixels. */
export function SettingsIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <circle cx="12" cy="12" r="3.2" />
      <path d="M12 2.8v2.6M12 18.6v2.6M20.2 12h-2.6M6.4 12H3.8M17.8 6.2l-1.8 1.8M8 16l-1.8 1.8M17.8 17.8L16 16M8 8L6.2 6.2" />
    </Glyph>
  );
}

/** Whoever is playing. */
export function PersonIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <circle cx="12" cy="8" r="3.6" />
      <path d="M4.8 20a7.2 7.2 0 0 1 14.4 0" />
    </Glyph>
  );
}

/** Friends: two people, one a little behind the other. */
export function FriendsIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <circle cx="9" cy="8.5" r="3.2" />
      <path d="M2.8 20a6.2 6.2 0 0 1 12.4 0" />
      <path d="M15.2 5.6a3.2 3.2 0 0 1 0 5.8M17.6 14.4a6.2 6.2 0 0 1 3.6 5.6" />
    </Glyph>
  );
}

/** A duel: two swords crossed. */
export function DuelIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M4 4l10.5 10.5M4 4h3.5L17 13.5M4 4v3.5L13.5 17" />
      <path d="M20 4L9.5 14.5M20 4h-3.5M20 4v3.5" />
      <path d="M13 16.5l4.5-4.5M15.25 14.25L19.5 18.5M18 20l2-2" />
      <path d="M11 16.5L6.5 12M8.75 14.25L4.5 18.5M6 20l-2-2" />
    </Glyph>
  );
}

/** A leaderboard: three steps of a podium, the middle one highest. */
export function PodiumIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M8.5 20V8h7v12M2.5 20v-7h6M15.5 20v-9h6v9M2 20h20" />
    </Glyph>
  );
}

/** Throwing a game away. */
export function DiscardIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M4 7h16M9.5 7V4.8h5V7M6.5 7l.9 12.2A1.9 1.9 0 0 0 9.3 21h5.4a1.9 1.9 0 0 0 1.9-1.8L17.5 7" />
    </Glyph>
  );
}

/** A solve, or anything else that came out right. */
export function TickIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M5 12.5l4.6 4.6L19 7.4" />
    </Glyph>
  );
}

/**
 * A padlock, closed or open.
 *
 * Closed: the shackle is a full loop into both sides of the body. Open: it is drawn pivoted off the
 * right side, the way every padlock icon reads "undone" — not a different picture, the same one
 * with the shackle swung clear.
 */
/** Print. A printer with a sheet coming out, which is what the button makes. */
export function PrintIcon(props: IconProps) {
  return (
    <Glyph {...props}>
      <path d="M7 9V4h10v5" />
      <rect x="3.5" y="9" width="17" height="8" rx="2" />
      <path d="M7 14h10v6H7z" />
    </Glyph>
  );
}

export function LockIcon({ open, size = 24, weight = 1.6 }: IconProps & { open?: boolean }) {
  return (
    <Glyph size={size} weight={weight}>
      <rect x="4.5" y="11" width="15" height="10" rx="2.2" />
      {open ? (
        <path d="M8 11V7.5a4 4 0 0 1 7.4-2.1" />
      ) : (
        <path d="M8 11V7.5a4 4 0 0 1 8 0V11" />
      )}
      <circle cx="12" cy="15.3" r="1.3" fill="currentColor" stroke="none" />
    </Glyph>
  );
}
