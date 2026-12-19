/// <reference types="vitest/config" />
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { defineConfig, type Plugin } from 'vite';
import react from '@vitejs/plugin-react';

// The API runs separately (dotnet run --project src/Hosts/LandBase.Api). In development Vite proxies /api so the refresh-token cookie
// (HttpOnly, SameSite=Strict, Path=/api/v1/auth) stays first-party. LANDBASE_API overrides the target.
const api = process.env.LANDBASE_API ?? 'http://localhost:5132';

/**
 * ADR-098: the user guides (docs/user-guide/*.md, one source) become static files under /help/ – emitted into dist/help at build time
 * and served from the docs folder in development. LANDBASE_USER_GUIDE overrides the folder (e.g. a container build context).
 */
function userGuides(): Plugin {
  const dir = resolve(__dirname, process.env.LANDBASE_USER_GUIDE ?? '../docs/user-guide');
  const guides = () => (existsSync(dir) ? readdirSync(dir).filter((n) => /^[\w-]+\.md$/.test(n)) : []);
  return {
    name: 'landcore-user-guides',
    configureServer(server) {
      server.middlewares.use('/help', (req, res, next) => {
        const name = decodeURIComponent((req.url ?? '').split('?')[0]!.replace(/^\//, ''));
        if (!guides().includes(name)) return next();
        res.setHeader('Content-Type', 'text/markdown; charset=utf-8');
        res.end(readFileSync(resolve(dir, name)));
      });
    },
    generateBundle() {
      const files = guides();
      if (files.length === 0) this.warn(`No user guides found in ${dir}: the in-app help will be empty.`);
      for (const n of files) this.emitFile({ type: 'asset', fileName: `help/${n}`, source: readFileSync(resolve(dir, n), 'utf8') });
    },
  };
}

export default defineConfig({
  plugins: [react(), userGuides()],
  server: { port: 5173, proxy: { '/api': { target: api, changeOrigin: false } } },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'] },
});
