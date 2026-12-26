// Serves a directory of published WebAssembly builds to this machine and to the LAN, so a phone on
// the same network can open the engine benchmark. No dependencies: node's own http server, the
// handful of types a .NET WebAssembly app is made of, and the precompressed .br / .gz copies the
// publish writes beside each file, served when the browser takes them — which is what a real
// deployment would send, and so what the page's "over the wire" figure should measure.
//
//   node scripts/wasm-serve.mjs <directory> [port]

import { createServer } from 'node:http';
import { createReadStream, existsSync, statSync } from 'node:fs';
import { networkInterfaces } from 'node:os';
import { extname, join, normalize, resolve, sep } from 'node:path';

const root = resolve(process.argv[2] ?? '.');
const port = Number(process.argv[3] ?? 5180);

const types = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.wasm': 'application/wasm',
  '.dll': 'application/octet-stream',
  '.pdb': 'application/octet-stream',
  '.dat': 'application/octet-stream',
  '.blat': 'application/octet-stream',
  '.map': 'application/json; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
};

function isFile(path) {
  return existsSync(path) && statSync(path).isFile();
}

createServer((request, response) => {
  const url = new URL(request.url ?? '/', 'http://localhost');
  let path = normalize(join(root, decodeURIComponent(url.pathname)));

  if (path !== root && !path.startsWith(root + sep)) {
    response.writeHead(403).end();
    return;
  }

  if (existsSync(path) && statSync(path).isDirectory()) {
    if (!url.pathname.endsWith('/')) {
      response.writeHead(301, { Location: `${url.pathname}/${url.search}` }).end();
      return;
    }
    path = join(path, 'index.html');
  }

  if (!isFile(path)) {
    response.writeHead(404, { 'Content-Type': 'text/plain' }).end('Not found');
    return;
  }

  const headers = {
    'Content-Type': types[extname(path)] ?? 'application/octet-stream',
    'Cache-Control': 'no-cache',
    Vary: 'Accept-Encoding',
  };

  const accepts = String(request.headers['accept-encoding'] ?? '');
  let served = path;
  if (/\bbr\b/.test(accepts) && isFile(`${path}.br`)) {
    served = `${path}.br`;
    headers['Content-Encoding'] = 'br';
  } else if (/\bgzip\b/.test(accepts) && isFile(`${path}.gz`)) {
    served = `${path}.gz`;
    headers['Content-Encoding'] = 'gzip';
  }

  headers['Content-Length'] = statSync(served).size;
  response.writeHead(200, headers);
  createReadStream(served).pipe(response);
}).listen(port, '0.0.0.0', () => {
  const addresses = Object.values(networkInterfaces())
    .flat()
    .filter((a) => a && a.family === 'IPv4' && !a.internal)
    .map((a) => a.address);

  console.log(`Serving ${root}`);
  console.log(`  this machine: http://localhost:${port}/`);
  for (const address of addresses) console.log(`  the LAN:      http://${address}:${port}/`);
  console.log('Ctrl+C to stop.');
});
