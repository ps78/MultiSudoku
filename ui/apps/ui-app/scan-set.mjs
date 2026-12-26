/**
 * The scan lab's acceptance set, served by the dev server and nothing else.
 *
 * `/__scans` lists `Resources/scans/`, hands out its photos and their truth files, and stores new
 * ones — so a phone pointed at the HTTPS dev server can take a photo, have the truth typed in
 * beside it, and land both in the repository without a cable. A deployment has no such route: this
 * plugin applies to `vite serve` only, and the lab treats its absence as "saving needs the dev
 * server" rather than as an error.
 *
 * Plain JavaScript beside the config, with a declaration file, because it needs node's file system
 * and the app's type checking deliberately has no node types in it.
 *
 * The rules: a photo is never overwritten (it is the evidence), a truth file may be (it is what
 * somebody typed, and gets corrected), and a name is a short lowercase slug, so nothing posted here
 * can reach outside the folder.
 */
import { mkdir, readdir, readFile, stat, writeFile } from 'node:fs/promises';
import path from 'node:path';

const NAME = /^[a-z0-9][a-z0-9_-]{0,47}\.(jpg|json)$/;
const MAX_BYTES = 25 * 1024 * 1024;

/** @returns {import('vite').Plugin} */
export function scanSet() {
  /** @type {string} */
  let folder = '';

  return {
    name: 'multisudoku-scan-set',
    apply: 'serve',
    configResolved(config) {
      folder = path.resolve(config.root, '../../../Resources/scans');
    },
    configureServer(server) {
      server.middlewares.use('/__scans', (request, response) => {
        handle(folder, request, response).catch((error) => {
          send(response, 500, 'text/plain', String(error instanceof Error ? error.message : error));
        });
      });
    },
  };
}

/**
 * @param {string} folder
 * @param {import('node:http').IncomingMessage} request
 * @param {import('node:http').ServerResponse} response
 */
async function handle(folder, request, response) {
  const file = decodeURIComponent((request.url ?? '/').split('?')[0].replace(/^\/+/, ''));

  if (file === '') {
    if (request.method !== 'GET') return send(response, 405, 'text/plain', 'Only GET here.');
    return send(response, 200, 'application/json', JSON.stringify(await list(folder)));
  }

  if (!NAME.test(file)) return send(response, 400, 'text/plain', `Not a name this folder takes: ${file}`);
  const target = path.join(folder, file);
  const type = file.endsWith('.json') ? 'application/json' : 'image/jpeg';

  if (request.method === 'GET') {
    try {
      return send(response, 200, type, await readFile(target));
    } catch {
      return send(response, 404, 'text/plain', `No ${file}.`);
    }
  }

  if (request.method === 'PUT') {
    const body = await read(request);
    if (type === 'image/jpeg') {
      if (await exists(target)) return send(response, 409, 'text/plain', `${file} is already in the set; photos are not replaced.`);
      if (body[0] !== 0xff || body[1] !== 0xd8) return send(response, 400, 'text/plain', 'That is not a JPEG.');
    } else {
      try {
        JSON.parse(body.toString('utf8'));
      } catch {
        return send(response, 400, 'text/plain', 'That is not JSON.');
      }
    }
    await mkdir(folder, { recursive: true });
    await writeFile(target, body);
    return send(response, 200, 'text/plain', `Saved ${file}.`);
  }

  return send(response, 405, 'text/plain', 'GET or PUT.');
}

/** Every photo, with its truth when there is one, in name order. */
async function list(folder) {
  let names = [];
  try {
    names = await readdir(folder);
  } catch {
    return [];
  }
  const photos = names.filter((name) => name.endsWith('.jpg')).sort();
  return Promise.all(
    photos.map(async (photo) => {
      const name = photo.slice(0, -4);
      let truth = null;
      try {
        truth = JSON.parse(await readFile(path.join(folder, `${name}.json`), 'utf8'));
      } catch {
        // not typed in yet
      }
      return { name, photo, truth };
    }),
  );
}

/** @param {string} file */
async function exists(file) {
  try {
    await stat(file);
    return true;
  } catch {
    return false;
  }
}

/** @param {import('node:http').IncomingMessage} request @returns {Promise<Buffer>} */
function read(request) {
  return new Promise((resolve, reject) => {
    /** @type {Buffer[]} */
    const chunks = [];
    let size = 0;
    request.on('data', (chunk) => {
      size += chunk.length;
      if (size > MAX_BYTES) {
        reject(new Error('Too large.'));
        request.destroy();
      } else {
        chunks.push(chunk);
      }
    });
    request.on('end', () => resolve(Buffer.concat(chunks)));
    request.on('error', reject);
  });
}

/**
 * @param {import('node:http').ServerResponse} response
 * @param {number} status
 * @param {string} type
 * @param {string | Buffer} body
 */
function send(response, status, type, body) {
  response.statusCode = status;
  response.setHeader('content-type', type);
  response.setHeader('cache-control', 'no-store');
  response.end(body);
}
