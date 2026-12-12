// Serves the public site for the AppHost's site-ssr resource (PP7.2a): builds the development configuration - which
// allows the hosts localhost and *.localhost - into a folder of its own, then runs the built server.mjs, the server that
// ships, with OpenTelemetry loaded first. Only the configuration differs from production (no optimization, development
// mode, the local hosts). A folder per run, so a second run or a test's AppHost never replaces the files a running server
// reads, and `npm run budget` never measures a development build.
//
// Each folder has an owner file beside it, written before the build, naming this process and then the server's. The
// folder goes when the server stops; one a hard stop left behind is cleared by a later start once neither process is
// running, so a server still serving - for however long - keeps its files.
//
// PORT, HOST, and the OTEL_* variables come from Aspire and pass straight through. No live reload: restart the resource
// after a change, or use `npm run start:site` outside Aspire.

import { spawn } from 'node:child_process';
import { mkdtemp, readFile, readdir, rm, stat, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const web = join(dirname(fileURLToPath(import.meta.url)), '..');
const ng = join(web, 'node_modules', '@angular', 'cli', 'bin', 'ng.js');
const telemetry = join(web, 'projects', 'pantrypress-site', 'telemetry', 'telemetry.mjs');
const prefix = 'pantrypress-site-ssr-';
const ownerSuffix = '.owner';
// A folder with no owner file is one whose start was stopped between making it and naming itself: older than this, no
// run is still about to claim it.
const unclaimedAfterMs = 60 * 60 * 1000;

await removeStaleBuilds();
const out = await mkdtemp(join(tmpdir(), prefix));
const owner = `${out}${ownerSuffix}`;
await writeFile(owner, String(process.pid));

let child;
let stopping = false;
for (const signal of ['SIGINT', 'SIGTERM']) {
  process.on(signal, () => {
    stopping = true;
    child?.kill(signal);
  });
}

child = start(process.execPath, [
  ng,
  'build',
  'pantrypress-site',
  '--configuration',
  'development',
  '--output-path',
  out,
]);
const built = await exited(child);
if (built !== 0 || stopping) {
  await cleanUp();
  process.exit(built || 1);
}

child = start(process.execPath, [
  '--import',
  pathToFileURL(telemetry).href,
  join(out, 'server', 'server.mjs'),
]);
await writeFile(owner, `${process.pid} ${child.pid}`);
const code = await exited(child);
await cleanUp();
process.exit(code ?? 1);

function start(command, args) {
  return spawn(command, args, {
    cwd: web,
    stdio: 'inherit',
    env: { ...process.env, NG_CLI_ANALYTICS: 'false' },
  });
}

function exited(running) {
  return new Promise((resolve) => running.on('exit', (code) => resolve(code)));
}

async function cleanUp() {
  await rm(out, { recursive: true, force: true });
  await rm(owner, { force: true });
}

async function removeStaleBuilds() {
  const root = tmpdir();
  for (const name of await readdir(root)) {
    if (!name.startsWith(prefix) || name.endsWith(ownerSuffix)) {
      continue;
    }

    const path = join(root, name);
    try {
      const pids = await readFile(`${path}${ownerSuffix}`, 'utf8').then(
        (text) => text.split(' ').map((pid) => Number.parseInt(pid, 10)),
        () => null,
      );
      if (pids === null) {
        if (Date.now() - (await stat(path)).mtimeMs < unclaimedAfterMs) {
          continue;
        }
      } else if (pids.some((pid) => Number.isInteger(pid) && isRunning(pid))) {
        continue;
      }

      await rm(path, { recursive: true, force: true });
      await rm(`${path}${ownerSuffix}`, { force: true });
    } catch {
      // Gone already, or still in use: either way not this start's to decide.
    }
  }
}

function isRunning(pid) {
  try {
    process.kill(pid, 0);
    return true;
  } catch (error) {
    // EPERM: the process exists but belongs to someone else.
    return error?.code === 'EPERM';
  }
}
