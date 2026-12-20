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

/**
 * Wave 3 performance (20-PERFORMANCE-REPORT.md): long-lived vendor chunks that change only when dependencies change, the Vietnamese
 * catalogue in its own chunk (it changes on almost every release, the vendor code does not), and MapLibre left to the lazy map chunk.
 * Groups only name chunks; what loads when is still decided by the import graph (route `lazy`, React.lazy, dynamic import()).
 */
const chunkGroups = [
  { name: 'vendor-react', test: /node_modules[\\/](react|react-dom|scheduler|react-router|use-sync-external-store|zustand)[\\/]/, priority: 30 },
  { name: 'vendor-data', test: /node_modules[\\/](@tanstack|i18next|react-i18next)[\\/]/, priority: 30 },
  { name: 'icons', test: /node_modules[\\/]lucide-react[\\/]/, minShareCount: 2, priority: 10 },
  { name: 'i18n-vi', test: /src[\\/]platform[\\/]i18n[\\/]vi\.json/, priority: 20 },
];

export default defineConfig({
  plugins: [react(), userGuides()],
  build: { rolldownOptions: { output: { codeSplitting: { groups: chunkGroups } } } },
  server: { port: 5173, proxy: { '/api': { target: api, changeOrigin: false } } },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'] },
});
