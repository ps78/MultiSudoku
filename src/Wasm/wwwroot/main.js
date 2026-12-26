// Loads the engine, then times every chosen task on every puzzle of the set, one call at a time —
// handing control back to the browser between calls so the page stays alive and shows progress.
// Native timings are shown beside each row when native.json sits next to this page; it is what
// `multisudoku engine-bench --json` writes, and scripts/wasm-bench.ps1 puts it there.

import { dotnet } from './_framework/dotnet.js';

const $ = (id) => document.getElementById(id);
const status = (text) => { $('status').textContent = text; };

const started = performance.now();
const { getAssemblyExports, getConfig } = await dotnet.create();
const engine = (await getAssemblyExports(getConfig().mainAssemblyName)).SudokuLib.Wasm.Exports;
const loadMs = performance.now() - started;

const set = await (await fetch('bench-data.json')).json();
const native = await fetch('native.json').then((r) => (r.ok ? r.json() : [])).catch(() => []);
const nativeMs = new Map(native.map((r) => [`${r.puzzle}|${r.task}`, r.elapsedMs]));

// what the browser actually fetched to get here, decompressed and on the wire
const framework = performance.getEntriesByType('resource').filter((e) => e.name.includes('/_framework/'));
const mb = (bytes) => (bytes / 1048576).toFixed(1);
const decoded = framework.reduce((sum, e) => sum + (e.decodedBodySize || 0), 0);
const transferred = framework.reduce((sum, e) => sum + (e.transferSize || 0), 0);

const build = /aot/i.test(location.pathname) ? 'AOT' : 'interpreted';
const environment = `${build} build · ${navigator.hardwareConcurrency ?? '?'} threads · ${navigator.userAgent}`;

status(`Ready. Runtime loaded in ${loadMs.toFixed(0)} ms · ${mb(decoded)} MB ` +
       `(${mb(transferred)} MB over the wire) · ${environment}`);

const shapeOf = (puzzle) => (puzzle.geometry.kind === 'cross5' ? 'cross' : '9x9');
const fmt = (ms) => (ms >= 100 ? ms.toFixed(0) : ms.toFixed(1));
const ratio = (ms, base) => (base ? ms / base : null);

function cell(text, cls) {
  const td = document.createElement('td');
  td.textContent = text;
  if (cls) td.className = cls;
  return td;
}

function ratioCell(r) {
  if (r === null) return cell('', 'num');
  return cell(`${r.toFixed(1)}×`, `num ${r > 1.05 ? 'slower' : r < 0.95 ? 'faster' : ''}`);
}

function summarise(results) {
  const groups = new Map();
  for (const r of results) {
    const key = `${r.task}|${r.shape}`;
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push(r);
  }

  const body = $('summary').querySelector('tbody');
  body.replaceChildren();
  const lines = [`# ${environment}`, `# runtime load ${loadMs.toFixed(0)} ms, ${mb(decoded)} MB`,
                 'task   shape  count   total ms   mean ms    max ms  x native  slowest'];

  for (const [key, rows] of groups) {
    const [task, shape] = key.split('|');
    const total = rows.reduce((s, r) => s + r.elapsedMs, 0);
    const slowest = rows.reduce((a, b) => (b.elapsedMs > a.elapsedMs ? b : a));
    const nativeTotal = rows.reduce((s, r) => s + (r.native ?? NaN), 0);
    const x = Number.isNaN(nativeTotal) ? null : ratio(total, nativeTotal);

    const tr = document.createElement('tr');
    tr.append(cell(task), cell(shape), cell(rows.length, 'num'), cell(fmt(total), 'num'),
              cell(fmt(total / rows.length), 'num'), cell(fmt(slowest.elapsedMs), 'num'),
              ratioCell(x), cell(slowest.puzzle));
    body.append(tr);

    lines.push(`${task.padEnd(6)} ${shape.padEnd(6)} ${String(rows.length).padStart(5)} ` +
               `${fmt(total).padStart(10)} ${fmt(total / rows.length).padStart(9)} ` +
               `${fmt(slowest.elapsedMs).padStart(9)} ${(x ? `${x.toFixed(1)}x` : '').padStart(9)}  ${slowest.puzzle}`);
  }

  $('copy').value = lines.join('\n');
}

async function run() {
  const tasks = [...document.querySelectorAll('input[name=task]:checked')].map((i) => i.value);
  const puzzles = set.puzzles.filter((p) =>
    shapeOf(p) === 'cross' ? $('crosses').checked : $('nines').checked);

  $('run').disabled = true;
  $('results').querySelector('tbody').replaceChildren();
  const yieldToBrowser = () => new Promise((resolve) => setTimeout(resolve, 0));

  // the same warm-up the native runner does, so neither side charges a first call to a puzzle
  const warmUp = set.puzzles.find((p) => p.geometry.kind === 'standard');
  for (const task of tasks) engine.Bench(JSON.stringify(warmUp), task);

  const results = [];
  let done = 0;
  for (const puzzle of puzzles) {
    for (const task of tasks) {
      status(`Running ${puzzle.name} · ${task} (${++done} of ${puzzles.length * tasks.length})…`);
      await yieldToBrowser();

      const result = JSON.parse(engine.Bench(JSON.stringify(puzzle), task));
      result.shape = shapeOf(puzzle);
      result.native = nativeMs.get(`${result.puzzle}|${result.task}`);
      results.push(result);

      const tr = document.createElement('tr');
      tr.append(cell(result.puzzle), cell(task), cell(fmt(result.elapsedMs), 'num'),
                cell(result.native === undefined ? '' : fmt(result.native), 'num'),
                ratioCell(ratio(result.elapsedMs, result.native)), cell(result.detail));
      $('results').querySelector('tbody').append(tr);
      summarise(results);
    }
  }

  status(`Done · ${environment}`);
  $('run').disabled = false;
}

$('run').addEventListener('click', run);
$('run').disabled = false;
if (new URLSearchParams(location.search).has('auto')) run();
