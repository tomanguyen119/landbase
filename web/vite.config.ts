/// <reference types="vitest/config" />
import { defineConfig } from 'vite';
import react from '@vitejs/plugin-react';

// The API runs separately (dotnet run --project src/Hosts/LandBase.Api). In development Vite proxies /api so the refresh-token cookie
// (HttpOnly, SameSite=Strict, Path=/api/v1/auth) stays first-party. LANDBASE_API overrides the target.
const api = process.env.LANDBASE_API ?? 'http://localhost:5132';

export default defineConfig({
  plugins: [react()],
  server: { port: 5173, proxy: { '/api': { target: api, changeOrigin: false } } },
  test: { environment: 'jsdom', include: ['src/**/*.test.{ts,tsx}'] },
});
