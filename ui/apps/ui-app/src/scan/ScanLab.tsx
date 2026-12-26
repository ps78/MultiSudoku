import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AppBar } from '../Chrome';
import {
  CORNER_TOLERANCE,
  blankTruth,
  clashes,
  cornerError,
  fromPoints,
  listSet,
  normaliseCells,
  photoUrl,
  savePhoto,
  saveTruth,
  summarise,
  toPoints,
  type Kind,
  type SetEntry,
  type Truth,
} from './acceptance';
import { grabFrame, useCamera } from './camera';
import { square } from './grid';
import { compose, cssMatrix3d, homographyFrom, scaling, type Point } from './homography';
import type { Bench, Detection, StepTimings } from './protocol';
import { DEFAULT_LONG_SIDE, startScanner } from './scanner';

/**
 * The scan lab, at `#scan-lab`: milestone M0 of docs/ar-plan.md, and deliberately not linked from
 * anywhere.
 *
 * It answers the spike's three questions on the device in hand. Does the camera open here — on a
 * phone through the published hostname and through the HTTPS dev server, and on a laptop's webcam?
 * Do steps 1 and 2 find the grid in real photos, and how long do they take on this device? And it
 * collects the acceptance set: a photo, the truth typed in beside it, and the grid's corners placed
 * by hand, saved into `Resources/scans/` when the dev server is the one serving the page.
 *
 * The overlay is the plan's fourth principle from the start: the 9x9 drawn over the picture is an
 * ordinary element under a CSS `matrix3d` built from the homography, so going live later is the same
 * drawing done every frame rather than a second renderer.
 */

interface Picture {
  url: string;
  blob: Blob;
  image: HTMLImageElement;
  width: number;
  height: number;
  /** The set entry it was opened from, or null for a new photo. */
  name: string | null;
}

type Found = Detection & { grab: number };

interface SetResult {
  name: string;
  found: boolean;
  /** The worst corner's distance from the truth, as a fraction of the side; null with no truth to compare. */
  error: number | null;
  /** Whether that is the answer the truth asks for: a grid where there is one, none where there is not. */
  right: boolean | null;
  find: number;
}

const LONG_SIDES = [480, 640, 800, 1024];
const STEPS: (keyof StepTimings)[] = ['scale', 'gray', 'threshold', 'label', 'outline', 'verify', 'find'];
const DEVICE_KEY = 'multisudoku.scanlab.device';

export function ScanLab({ playerName }: { playerName: string }) {
  const scanner = useMemo(() => startScanner(), []);
  const [longSide, setLongSide] = useState(DEFAULT_LONG_SIDE);
  const [debug, setDebug] = useState(false);

  const cameraControl = useCamera();
  const { camera, devices, deviceId } = cameraControl;
  const [live, setLive] = useState(true);
  const [liveFound, setLiveFound] = useState<Found | null>(null);
  const liveTimes = useRef<{ find: number; grab: number; at: number }[]>([]);
  const [liveSummary, setLiveSummary] = useState('');
  const videoRef = useRef<HTMLVideoElement>(null);
  const [videoSize, setVideoSize] = useState({ width: 16, height: 9 });

  const [picture, setPicture] = useState<Picture | null>(null);
  const [found, setFound] = useState<Found | null>(null);
  const [marked, setMarked] = useState<Point[] | null>(null);
  const [bench, setBench] = useState<Bench | null>(null);
  const [error, setError] = useState<string | null>(null);

  const [set, setSet] = useState<SetEntry[] | null | undefined>(undefined);
  const [results, setResults] = useState<SetResult[] | null>(null);
  const [running, setRunning] = useState(false);
  const [truth, setTruth] = useState<Truth>(() => blankTruth('', readDevice()));
  const [name, setName] = useState('');
  const [saved, setSaved] = useState<string | null>(null);

  const refreshSet = useCallback(() => {
    void listSet().then(setSet);
  }, []);
  useEffect(refreshSet, [refreshSet]);

  // The object URL goes with the picture.
  useEffect(() => () => {
    if (picture) URL.revokeObjectURL(picture.url);
  }, [picture]);

  // ---- the camera ---------------------------------------------------------------------------

  const stopCamera = useCallback(() => {
    cameraControl.stop();
    setLiveFound(null);
  }, [cameraControl.stop]);

  function startCamera(wanted = deviceId) {
    setPicture(null);
    setFound(null);
    return cameraControl.start(wanted || undefined);
  }

  useEffect(() => {
    cameraControl.attach(videoRef.current);
  }, [cameraControl.attach, camera, picture]);

  // Detection on every frame the worker is free for. A frame that arrives while it is busy is
  // dropped rather than queued: a queue is an outline that falls further behind the paper.
  useEffect(() => {
    const video = videoRef.current;
    if (!video || !scanner || camera.state !== 'on' || picture || !live) return;
    let stopped = false;
    liveTimes.current = [];

    const tick = async () => {
      if (stopped) return;
      if (!scanner.busy && video.readyState >= 2 && video.videoWidth > 0) {
        try {
          const detection = await scanner.detect(video, { longSide });
          if (stopped) return;
          setLiveFound(detection);
          const times = liveTimes.current;
          times.push({ find: detection.timings.find, grab: detection.grab, at: performance.now() });
          if (times.length > 90) times.shift();
          if (times.length % 10 === 0) setLiveSummary(describeLive(times));
        } catch {
          // a frame that could not be read is a frame skipped
        }
      }
      next();
    };
    const next = () => {
      if (stopped) return;
      if ('requestVideoFrameCallback' in video) video.requestVideoFrameCallback(() => void tick());
      else requestAnimationFrame(() => void tick());
    };
    next();
    return () => {
      stopped = true;
    };
  }, [scanner, camera, picture, live, longSide]);

  async function capture() {
    const video = videoRef.current;
    const blob = video ? await grabFrame(video) : null;
    if (blob) await open(blob, null);
  }

  // ---- a still ------------------------------------------------------------------------------

  async function open(blob: Blob, entry: string | null, known?: Truth | null) {
    setError(null);
    setSaved(null);
    setBench(null);
    const url = URL.createObjectURL(blob);
    const image = new Image();
    image.src = url;
    try {
      await image.decode();
    } catch {
      URL.revokeObjectURL(url);
      setError('That picture could not be read.');
      return;
    }
    const next: Picture = { url, blob, image, width: image.naturalWidth, height: image.naturalHeight, name: entry };
    setPicture(next);
    setName(entry ?? suggestName(set ?? [], known?.kind ?? truth.kind));
    setTruth(known ?? { ...blankTruth(`${entry ?? ''}.jpg`, readDevice()), kind: truth.kind });
    setMarked(known?.corners?.length === 4 ? toPoints(known.corners) : null);
    const detection = await detectStill(next);
    if (known?.corners?.length !== 4 && detection) setMarked(cornersIn(detection));
  }

  async function detectStill(target = picture, size = longSide, withDebug = debug) {
    if (!scanner || !target) return null;
    try {
      const detection = await scanner.detect(target.image, { longSide: size, debug: withDebug });
      setFound(detection);
      return detection;
    } catch (problem) {
      setError(problem instanceof Error ? problem.message : String(problem));
      return null;
    }
  }

  async function timeIt() {
    if (!scanner || !found) return;
    setBench(await scanner.bench(50));
  }

  async function openEntry(entry: SetEntry) {
    stopCamera();
    const response = await fetch(photoUrl(entry.photo));
    if (!response.ok) {
      setError(`${entry.photo} could not be fetched.`);
      return;
    }
    await open(await response.blob(), entry.name, entry.truth);
  }

  async function runSet() {
    if (!scanner || !set) return;
    setRunning(true);
    const out: SetResult[] = [];
    for (const entry of set) {
      try {
        const blob = await (await fetch(photoUrl(entry.photo))).blob();
        const bitmap = await createImageBitmap(blob);
        const detection = await scanner.detect(bitmap, { longSide });
        bitmap.close();
        const corners = cornersIn(detection);
        const truthCorners = entry.truth?.corners?.length === 4 ? toPoints(entry.truth.corners) : null;
        const error = corners && truthCorners ? cornerError(corners, truthCorners) : null;
        const right = !entry.truth
          ? null
          : truthCorners
            ? error !== null && error <= CORNER_TOLERANCE
            : corners === null;
        out.push({ name: entry.name, found: corners !== null, error, right, find: detection.timings.find });
      } catch {
        out.push({ name: entry.name, found: false, error: null, right: entry.truth ? false : null, find: 0 });
      }
      setResults([...out]);
    }
    setRunning(false);
  }

  async function save() {
    if (!picture) return;
    const checked = checkTruth(truth, name, set ?? [], picture.name);
    if (typeof checked === 'string') {
      setError(checked);
      return;
    }
    const complete: Truth = { ...checked, photo: `${name}.jpg`, corners: marked && marked.length === 4 ? fromPoints(marked) : null };
    try {
      if (picture.name === null) await savePhoto(name, picture.blob);
      await saveTruth(name, complete);
      storeDevice(truth.device);
      setPicture({ ...picture, name });
      setTruth(complete);
      setSaved(`Saved ${name} to Resources/scans.`);
      setError(null);
      refreshSet();
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure));
    }
  }

  function download() {
    if (!picture) return;
    const complete: Truth = { ...truth, photo: `${name || 'scan'}.jpg`, corners: marked && marked.length === 4 ? fromPoints(marked) : null };
    saveAs(picture.blob, `${name || 'scan'}.jpg`);
    saveAs(new Blob([JSON.stringify(complete, null, 2) + '\n'], { type: 'application/json' }), `${name || 'scan'}.json`);
  }

  // ---- what is shown ------------------------------------------------------------------------

  const stillCorners = found ? cornersIn(found) : null;
  const liveCorners = liveFound ? cornersIn(liveFound) : null;
  const report = describeReport({ found, bench, liveSummary, results, longSide });

  return (
    <div className="app scanlab">
      <AppBar title="Scan lab" back="" backLabel="Home" playerName={playerName} />

      <div className="scroll">
        <p className="lede">
          Milestone M0 of the scan plan: does the camera open here, is the grid found, and how long
          does finding it take on this device. Nothing leaves the device unless you save it to the
          acceptance set, which only the dev server accepts.
        </p>

        <div className="scanlab-controls">
          {camera.state === 'on' ? (
            <>
              <button onClick={() => void capture()} disabled={!!picture}>Capture</button>
              <button onClick={stopCamera}>Camera off</button>
            </>
          ) : (
            <button onClick={() => void startCamera()} disabled={camera.state === 'starting'}>
              {camera.state === 'starting' ? 'Starting…' : 'Camera'}
            </button>
          )}
          <label className="scanlab-file">
            Photo…
            <input
              type="file"
              accept="image/*"
              onChange={(event) => {
                const file = event.target.files?.[0];
                event.target.value = '';
                if (file) {
                  stopCamera();
                  void open(file, null);
                }
              }}
            />
          </label>
          {picture && camera.state === 'on' && <button onClick={() => setPicture(null)}>Back to camera</button>}
        </div>

        <div className="scanlab-controls">
          <label>
            Frame{' '}
            <select
              value={longSide}
              onChange={(event) => {
                const size = Number(event.target.value);
                setLongSide(size);
                setBench(null);
                void detectStill(picture, size);
              }}
            >
              {LONG_SIDES.map((size) => (
                <option key={size} value={size}>{size} px</option>
              ))}
            </select>
          </label>
          {camera.state === 'on' && devices.length > 1 && (
            <select value={deviceId} onChange={(event) => void startCamera(event.target.value)} aria-label="Camera">
              {devices.map((d, k) => (
                <option key={d.deviceId} value={d.deviceId}>{d.label || `Camera ${k + 1}`}</option>
              ))}
            </select>
          )}
          {camera.state === 'on' && !picture && (
            <label>
              <input type="checkbox" checked={live} onChange={(event) => setLive(event.target.checked)} /> Find live
            </label>
          )}
          <label>
            <input
              type="checkbox"
              checked={debug}
              onChange={(event) => {
                setDebug(event.target.checked);
                void detectStill(picture, longSide, event.target.checked);
              }}
            />{' '}
            Debug
          </label>
        </div>

        {(camera.state === 'refused' || camera.state === 'unavailable') && <p className="banner error">{camera.message}</p>}
        {error && <p className="banner error">{error}</p>}

        {picture ? (
          <Stage
            width={picture.width}
            height={picture.height}
            media={<img src={picture.url} alt="The photo being scanned" />}
            projected={marked ?? stillCorners}
          >
            {(found?.outlines ?? []).map((outline, k) => (
              <polygon key={k} className="scanlab-candidate" points={pointsAttr(outline.corners.map((p) => unscale(p, found!.scale)))} />
            ))}
            {stillCorners && <polygon className="scanlab-found" points={pointsAttr(stillCorners)} />}
            {marked && <Handles corners={marked} onChange={setMarked} size={Math.max(picture.width, picture.height)} />}
          </Stage>
        ) : camera.state === 'on' ? (
          <Stage
            width={videoSize.width}
            height={videoSize.height}
            media={
              // Not mirrored: mirroring is right for a face and wrong for print. playsInline and
              // muted, or Safari on a phone takes the video full screen and the overlay with it.
              <video
                ref={videoRef}
                playsInline
                muted
                autoPlay
                onLoadedMetadata={(event) =>
                  setVideoSize({ width: event.currentTarget.videoWidth, height: event.currentTarget.videoHeight })
                }
              />
            }
            projected={liveFound ? cornersIn(liveFound) : null}
          >
            {liveCorners && <polygon className="scanlab-found" points={pointsAttr(liveCorners)} />}
          </Stage>
        ) : (
          <p className="note">Open the camera, or choose a photo.</p>
        )}

        {picture && found && (
          <section className="note scanlab-result">
            <p>
              <strong>{verdict(found)}</strong> · frame {found.frame.width}×{found.frame.height}
              {found.lines && <> · weakest line {Math.round(100 * Math.min(...found.lines.rows, ...found.lines.cols))}%, between lines {Math.round(100 * found.lines.between)}%</>}
            </p>
            <TimingTable rows={[{ label: 'This run', timings: found.timings }]} />
            <div className="scanlab-controls">
              <button onClick={() => void timeIt()}>Time 50 runs</button>
            </div>
            {bench && <BenchTable bench={bench} />}
          </section>
        )}

        {camera.state === 'on' && !picture && liveSummary && <p className="note">{liveSummary}</p>}

        {debug && found?.debug && <DebugView found={found} />}

        {picture && (
          <section className="note scanlab-truth">
            <h3>What is on the paper</h3>
            <p>
              Drag the four corners onto the outer edge of the grid’s border, then type the digits row
              by row: <code>.</code> or <code>0</code> for an empty cell, spaces and line breaks as you
              like.
            </p>
            <div className="scanlab-fields">
              <label>
                Name <input value={name} onChange={(event) => setName(event.target.value.toLowerCase())} disabled={picture.name !== null} />
              </label>
              <label>
                Device <input value={truth.device} onChange={(event) => setTruth({ ...truth, device: event.target.value })} />
              </label>
              <label>
                On the paper{' '}
                <select value={truth.kind} onChange={(event) => setTruth({ ...truth, kind: event.target.value as Kind })}>
                  <option value="empty">clues only</option>
                  <option value="partial">partly solved</option>
                  <option value="completed">completed</option>
                  <option value="no-grid">no 9x9</option>
                </select>
              </label>
              <label>
                <input
                  type="checkbox"
                  checked={truth.pencilMarks}
                  onChange={(event) => setTruth({ ...truth, pencilMarks: event.target.checked })}
                />{' '}
                Pencil marks
              </label>
            </div>
            <div className="scanlab-cells">
              <label>
                Printed
                <textarea rows={9} spellCheck={false} value={grid(truth.clues)} onChange={(event) => setTruth({ ...truth, clues: event.target.value })} />
              </label>
              <label>
                Handwritten
                <textarea rows={9} spellCheck={false} value={grid(truth.entries)} onChange={(event) => setTruth({ ...truth, entries: event.target.value })} />
              </label>
            </div>
            <label className="scanlab-wide">
              Notes <input value={truth.notes} onChange={(event) => setTruth({ ...truth, notes: event.target.value })} />
            </label>
            <div className="scanlab-controls">
              <button onClick={() => setMarked(truth.kind === 'no-grid' ? null : stillCorners)} disabled={!stillCorners}>
                Corners from found
              </button>
              {set ? <button onClick={() => void save()}>Save to the set</button> : <button onClick={download}>Download</button>}
            </div>
            {saved && <p className="banner good">{saved}</p>}
            {set === null && <p>The set is saved through the dev server; here it can only be downloaded and put in Resources/scans by hand.</p>}
          </section>
        )}

        {set && (
          <section className="note">
            <h3>Acceptance set</h3>
            <p>
              {set.length} photos in Resources/scans, {set.filter((e) => e.truth?.corners?.length === 4 || e.truth?.kind === 'no-grid').length} with
              their corners marked.
            </p>
            <div className="scanlab-controls">
              <button onClick={() => void runSet()} disabled={running || set.length === 0}>
                {running ? 'Running…' : `Run the set at ${longSide} px`}
              </button>
            </div>
            <table className="scanlab-table">
              <thead>
                <tr>
                  <th>Photo</th>
                  <th>Kind</th>
                  <th>Grid</th>
                  <th>Off by</th>
                  <th>ms</th>
                </tr>
              </thead>
              <tbody>
                {set.map((entry) => {
                  const result = results?.find((r) => r.name === entry.name);
                  return (
                    <tr key={entry.name} className={result?.right === false ? 'wrong' : undefined}>
                      <td>
                        <button className="link" onClick={() => void openEntry(entry)}>{entry.name}</button>
                      </td>
                      <td>{entry.truth?.kind ?? '—'}</td>
                      <td>{result ? (result.found ? 'found' : 'none') : ''}</td>
                      <td>{result?.error != null ? `${(result.error * 100).toFixed(1)}%` : ''}</td>
                      <td>{result ? result.find.toFixed(1) : ''}</td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </section>
        )}

        {report && (
          <section className="note">
            <h3>Report</h3>
            <pre className="scanlab-report">{report}</pre>
            <div className="scanlab-controls">
              <button onClick={() => void navigator.clipboard?.writeText(report)}>Copy</button>
            </div>
          </section>
        )}
      </div>
    </div>
  );
}

// ---------------------------------------------------------------------------------------------
// The picture and what is drawn on it
// ---------------------------------------------------------------------------------------------

/**
 * A photo or the camera, with an SVG laid exactly over it in the picture's own pixels, and the 9x9
 * projected onto the grid through `matrix3d`.
 */
function Stage({
  width,
  height,
  media,
  projected,
  children,
}: {
  width: number;
  height: number;
  media: React.ReactNode;
  /** The corners to project the 9x9 onto, in the picture's pixels. */
  projected?: Point[] | null;
  children?: React.ReactNode;
}) {
  const ref = useRef<HTMLDivElement>(null);
  const [shown, setShown] = useState(0);
  useEffect(() => {
    const element = ref.current;
    if (!element) return;
    const observer = new ResizeObserver(() => setShown(element.clientWidth));
    observer.observe(element);
    setShown(element.clientWidth);
    return () => observer.disconnect();
  }, []);

  return (
    <div className="scanlab-stage" ref={ref}>
      {media}
      {projected && shown > 0 && <Projection corners={projected} k={shown / width} />}
      <svg viewBox={`0 0 ${width} ${height}`} preserveAspectRatio="none" className="scanlab-overlay">
        {children}
      </svg>
    </div>
  );
}

/** The side, in its own units, of the 9x9 drawn through the homography. */
const PROJECTED = 900;

/** A flat 9x9 drawing, put onto the paper by a CSS transform alone. */
function Projection({ corners, k }: { corners: readonly Point[]; k: number }) {
  const H = homographyFrom(square(PROJECTED), corners);
  if (!H) return null;
  const lines = [];
  for (let i = 0; i <= 9; i++) {
    const at = (i * PROJECTED) / 9;
    const heavy = i % 3 === 0;
    lines.push(
      <line key={`h${i}`} x1={0} y1={at} x2={PROJECTED} y2={at} className={heavy ? 'heavy' : undefined} />,
      <line key={`v${i}`} x1={at} y1={0} x2={at} y2={PROJECTED} className={heavy ? 'heavy' : undefined} />,
    );
  }
  return (
    <div
      className="scanlab-projection"
      style={{ width: PROJECTED, height: PROJECTED, transform: cssMatrix3d(compose(scaling(k), H)) }}
    >
      <svg viewBox={`0 0 ${PROJECTED} ${PROJECTED}`} width={PROJECTED} height={PROJECTED}>
        {lines}
      </svg>
    </div>
  );
}

/** The four marked corners, each draggable, and the outline between them. */
function Handles({ corners, onChange, size }: { corners: Point[]; onChange: (corners: Point[]) => void; size: number }) {
  const dragging = useRef<number | null>(null);
  const r = size / 70;

  const move = (event: React.PointerEvent<SVGCircleElement>) => {
    const index = dragging.current;
    const svg = event.currentTarget.ownerSVGElement;
    if (index === null || !svg) return;
    const box = svg.getBoundingClientRect();
    const view = svg.viewBox.baseVal;
    const point = {
      x: ((event.clientX - box.left) / box.width) * view.width,
      y: ((event.clientY - box.top) / box.height) * view.height,
    };
    onChange(corners.map((c, k) => (k === index ? point : c)));
  };

  return (
    <g>
      <polygon className="scanlab-marked" points={pointsAttr(corners)} />
      {corners.map((c, k) => (
        <circle
          key={k}
          className="scanlab-handle"
          cx={c.x}
          cy={c.y}
          r={r}
          onPointerDown={(event) => {
            dragging.current = k;
            event.currentTarget.setPointerCapture(event.pointerId);
          }}
          onPointerMove={move}
          onPointerUp={() => {
            dragging.current = null;
          }}
        />
      ))}
    </g>
  );
}

/** The ink and the flattened grid, as the worker saw them. */
function DebugView({ found }: { found: Found }) {
  const ink = useRef<HTMLCanvasElement>(null);
  const flat = useRef<HTMLCanvasElement>(null);

  useEffect(() => {
    const debug = found.debug;
    if (!debug) return;
    paint(ink.current, found.frame.width, found.frame.height, (i) => (debug.ink[i] ? 0 : 255));
    if (debug.rectified) {
      const rectified = debug.rectified;
      paint(flat.current, debug.rectifiedSize, debug.rectifiedSize, (i) => rectified[i]!);
    }
  }, [found]);

  return (
    <section className="note scanlab-debug">
      <h3>What the worker saw</h3>
      <canvas ref={ink} />
      {found.debug?.rectified && <canvas ref={flat} />}
    </section>
  );
}

function paint(canvas: HTMLCanvasElement | null, width: number, height: number, value: (i: number) => number) {
  const context = canvas?.getContext('2d');
  if (!canvas || !context) return;
  canvas.width = width;
  canvas.height = height;
  const image = context.createImageData(width, height);
  for (let i = 0; i < width * height; i++) {
    const v = value(i);
    image.data[i * 4] = v;
    image.data[i * 4 + 1] = v;
    image.data[i * 4 + 2] = v;
    image.data[i * 4 + 3] = 255;
  }
  context.putImageData(image, 0, 0);
}

function TimingTable({ rows }: { rows: { label: string; timings: StepTimings }[] }) {
  return (
    <table className="scanlab-table">
      <thead>
        <tr>
          <th />
          {STEPS.map((step) => (
            <th key={step}>{step}</th>
          ))}
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.label}>
            <th>{row.label}</th>
            {STEPS.map((step) => (
              <td key={step}>{row.timings[step].toFixed(1)}</td>
            ))}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

function BenchTable({ bench }: { bench: Bench }) {
  const of = (q: 'median' | 'p95') =>
    Object.fromEntries(STEPS.map((step) => [step, summarise(bench.runs.map((r) => r[step]))[q]])) as unknown as StepTimings;
  return (
    <TimingTable
      rows={[
        { label: `Median of ${bench.runs.length}`, timings: of('median') },
        { label: '95th percentile', timings: of('p95') },
      ]}
    />
  );
}

// ---------------------------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------------------------

/**
 * The found corners in the picture's own pixels, or null when no grid was found — never an empty
 * list, which saved as the truth reads as a grid with no corners rather than as no grid.
 */
function cornersIn(detection: Detection): Point[] | null {
  return detection.corners ? detection.corners.map((p) => unscale(p, detection.scale)) : null;
}

function unscale(p: Point, scale: number): Point {
  return { x: p.x / scale, y: p.y / scale };
}

function pointsAttr(points: readonly Point[]): string {
  return points.map((p) => `${p.x},${p.y}`).join(' ');
}

function verdict(found: Detection): string {
  if (found.corners) return 'A 9x9 found';
  return found.reason === 'not-9x9' ? 'An outline, but not a 9x9' : 'Nothing like a grid';
}

/** Cells laid out nine to a line for the text box, when they are a whole grid. */
function grid(cells: string): string {
  return /^[1-9.]{81}$/.test(cells) ? (cells.match(/.{9}/g) ?? []).join('\n') : cells;
}

/** The truth as typed with its cells in the 81-character form, or what is wrong with it. */
function checkTruth(truth: Truth, name: string, set: SetEntry[], opened: string | null): Truth | string {
  if (!/^[a-z0-9][a-z0-9_-]{0,47}$/.test(name)) return 'The name is lowercase letters, digits, - and _.';
  if (opened === null && set.some((e) => e.name === name)) return `${name} is already in the set.`;
  const clues = normaliseCells(truth.clues);
  const entries = normaliseCells(truth.entries);
  if (!clues) return 'Printed is not 81 cells.';
  if (!entries) return 'Handwritten is not 81 cells.';
  const both = clashes(clues, entries);
  if (both.length > 0) return `Cell ${both[0]! + 1} is both printed and handwritten.`;
  return { ...truth, clues, entries };
}

/** The next free name of the kind chosen: `partial005` after `partial004`, as the set is named. */
function suggestName(set: SetEntry[], kind: Kind): string {
  const base = kind === 'no-grid' ? 'nogrid' : kind;
  for (let n = 1; ; n++) {
    const candidate = `${base}${String(n).padStart(3, '0')}`;
    if (!set.some((e) => e.name === candidate)) return candidate;
  }
}

function describeLive(times: { find: number; grab: number; at: number }[]): string {
  const find = summarise(times.map((t) => t.find));
  const grab = summarise(times.map((t) => t.grab));
  const seconds = (times[times.length - 1]!.at - times[0]!.at) / 1000;
  const rate = seconds > 0 ? (times.length - 1) / seconds : 0;
  return `Live: ${rate.toFixed(1)} detections a second over the last ${times.length}; find median ${find.median.toFixed(1)} ms, p95 ${find.p95.toFixed(1)} ms; grabbing the frame ${grab.median.toFixed(1)} ms.`;
}

function describeReport({
  found,
  bench,
  liveSummary,
  results,
  longSide,
}: {
  found: Detection | null;
  bench: Bench | null;
  liveSummary: string;
  results: SetResult[] | null;
  longSide: number;
}): string {
  if (!found && !bench && !liveSummary && !results) return '';
  const lines = [`Scan lab (M0) — ${new Date().toISOString().slice(0, 10)}`, navigator.userAgent, `Cores: ${navigator.hardwareConcurrency ?? '?'}, frame long side ${longSide} px`];
  if (bench) {
    const s = (step: keyof StepTimings) => summarise(bench.runs.map((r) => r[step]));
    lines.push(
      `Steps 1–2 on ${bench.frame.width}×${bench.frame.height}, ${bench.runs.length} runs: median ${s('find').median.toFixed(1)} ms, p95 ${s('find').p95.toFixed(1)} ms`,
      `  threshold ${s('threshold').median.toFixed(1)}, label ${s('label').median.toFixed(1)}, outline ${s('outline').median.toFixed(1)}, verify ${s('verify').median.toFixed(1)}, gray ${s('gray').median.toFixed(1)} ms`,
    );
  }
  if (found) lines.push(`Scaling the picture to the frame: ${found.timings.scale.toFixed(1)} ms`);
  if (liveSummary) lines.push(liveSummary);
  if (results && results.length > 0) {
    const judged = results.filter((r) => r.right !== null);
    const errors = results.flatMap((r) => (r.error === null ? [] : [r.error]));
    const find = summarise(results.map((r) => r.find).filter((t) => t > 0));
    lines.push(
      `Acceptance set: ${judged.filter((r) => r.right).length} of ${judged.length} right, ${results.filter((r) => r.found).length} of ${results.length} with a grid found`,
      `  worst corner ${errors.length ? (Math.max(...errors) * 100).toFixed(2) : '—'}% of the side, median ${errors.length ? (summarise(errors).median * 100).toFixed(2) : '—'}%`,
      `  find, one cold run per photo: median ${find.median.toFixed(1)} ms, p95 ${find.p95.toFixed(1)} ms, max ${find.max.toFixed(1)} ms`,
    );
  }
  return lines.join('\n');
}

function saveAs(blob: Blob, file: string) {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = file;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

function readDevice(): string {
  try {
    return localStorage.getItem(DEVICE_KEY) ?? '';
  } catch {
    return '';
  }
}

function storeDevice(device: string) {
  try {
    localStorage.setItem(DEVICE_KEY, device);
  } catch {
    // remembered for convenience only
  }
}
