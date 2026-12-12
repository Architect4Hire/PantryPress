import { defineConfig, devices } from '@playwright/test';

/**
 * Browser runs for the public site (PP7.2): its production build, served by its own Node server on a port of its own,
 * as readers will get it. The build allows no host until hosting is decided (PP7.13a/PP9.3), so this run allows the
 * loopback alone. `npm run e2e:site`.
 */
const port = 4320;

export default defineConfig({
  testDir: './e2e-site',
  testMatch: '**/*.e2e.ts',
  fullyParallel: true,
  forbidOnly: !!process.env['CI'],
  retries: process.env['CI'] ? 1 : 0,
  reporter: process.env['CI'] ? 'github' : 'list',
  use: {
    baseURL: `http://localhost:${port}`,
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'chromium', use: { ...devices['Desktop Chrome'] } },
    { name: 'firefox', use: { ...devices['Desktop Firefox'] } },
    { name: 'webkit', use: { ...devices['Desktop Safari'] } },
  ],
  webServer: {
    command: 'npx ng build pantrypress-site && node dist/pantrypress-site/server/server.mjs',
    env: { PORT: String(port), NG_ALLOWED_HOSTS: 'localhost' },
    url: `http://localhost:${port}/`,
    reuseExistingServer: false,
    timeout: 180_000,
  },
});
