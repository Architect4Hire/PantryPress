// Starts the built public site (`ng build pantrypress-site`) as production runs it - the Node app engine in
// dist/pantrypress-site/server/server.mjs - on a free local port, for the budget check and the render-time measurement
// (PP7.2). The production build allows no host (PP7.13a/PP9.3 decide hosting), so `localhost` is allowed for this run
// alone through NG_ALLOWED_HOSTS. A caller may add variables of its own (`check-site-server.mjs`).
import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { createServer } from 'node:net';
import { join } from 'node:path';

export const siteDist = join(import.meta.dirname, '..', 'dist', 'pantrypress-site');
export const browserDir = join(siteDist, 'browser');

export async function startSite({ env = {} } = {}) {
  const entry = join(siteDist, 'server', 'server.mjs');
  if (!existsSync(entry)) {
    throw new Error('No site build found: run `npm run build:site` first.');
  }
  const port = await freePort();
  const child = spawn(process.execPath, [entry], {
    env: { ...process.env, PORT: String(port), NG_ALLOWED_HOSTS: 'localhost', ...env },
    stdio: ['ignore', 'pipe', 'pipe'],
  });
  let output = '';
  child.stdout.on('data', (chunk) => (output += chunk));
  child.stderr.on('data', (chunk) => (output += chunk));

  const origin = `http://localhost:${port}`;
  const stop = () =>
    new Promise((resolve) => {
      if (child.exitCode !== null) {
        resolve();
        return;
      }
      child.once('exit', () => resolve());
      child.kill();
    });

  for (let attempt = 0; attempt < 100; attempt++) {
    if (child.exitCode !== null) {
      throw new Error(`The site server exited (${child.exitCode}):\n${output}`);
    }
    try {
      // A static file, never a page: the budget compares the very first render with the next (ARCH-005).
      await fetch(`${origin}/favicon.ico`);
      return { origin, stop };
    } catch {
      await new Promise((resolve) => setTimeout(resolve, 100));
    }
  }
  await stop();
  throw new Error(`The site server did not start:\n${output}`);
}

function freePort() {
  return new Promise((resolve, reject) => {
    const server = createServer();
    server.once('error', reject);
    // Every interface, as Express listens, so the port is free where the site will bind it.
    server.listen(0, () => {
      const { port } = server.address();
      server.close(() => resolve(port));
    });
  });
}
