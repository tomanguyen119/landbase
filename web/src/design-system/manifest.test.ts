import { existsSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

/** Web app manifest: every icon entry points at a real file of the declared size and type (icons rendered by scripts/build-app-icons.cjs). */
const pub = resolve(__dirname, '../../public');
const manifest = JSON.parse(readFileSync(resolve(pub, 'manifest.webmanifest'), 'utf8')) as {
  icons: { src: string; sizes: string; type: string; purpose: string }[];
};

const pngSize = (file: string) => {
  const b = readFileSync(file);
  expect(b.subarray(1, 4).toString('ascii')).toBe('PNG');
  return `${b.readUInt32BE(16)}x${b.readUInt32BE(20)}`;
};

describe('manifest.webmanifest icons', () => {
  it('every icon file exists and matches its declared size and type', () => {
    for (const icon of manifest.icons) {
      const file = resolve(pub, `.${icon.src}`);
      expect(existsSync(file), icon.src).toBe(true);
      if (icon.type === 'image/png') expect(pngSize(file), icon.src).toBe(icon.sizes);
      if (icon.type === 'image/svg+xml') {
        expect(icon.sizes).toBe('any');
        expect(readFileSync(file, 'utf8')).toMatch(/^<svg[^>]+viewBox=/);
      }
    }
  });

  it('has any + maskable PNGs at 192 and 512, and an SVG icon', () => {
    const has = (sizes: string, purpose: string, type = 'image/png') =>
      manifest.icons.some((i) => i.sizes === sizes && i.purpose === purpose && i.type === type);
    expect(has('192x192', 'any')).toBe(true);
    expect(has('512x512', 'any')).toBe(true);
    expect(has('192x192', 'maskable')).toBe(true);
    expect(has('512x512', 'maskable')).toBe(true);
    expect(has('any', 'any', 'image/svg+xml')).toBe(true);
  });
});
