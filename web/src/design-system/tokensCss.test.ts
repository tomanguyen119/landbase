import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { chartCss } from './charts/palette';
import { tokensCss } from './tokens';

/**
 * ADR-108: the site CSP is `style-src 'self'`, which blocks <style> elements injected at runtime. Token and chart variables therefore ship as a
 * static stylesheet (tokens.css, imported by app/index.css) generated from tokens.ts. This test fails when tokens.css is stale;
 * regenerate with `LC_WRITE_TOKENS=1 npx vitest run src/design-system/tokensCss.test.ts`.
 */
export const generatedTokensCss = () =>
  `/* GENERATED from src/design-system/tokens.ts + charts/palette.ts – do not edit (ADR-108). */\n${tokensCss()}\n${chartCss()}\n`;

const file = resolve(__dirname, 'tokens.css');

describe('static token stylesheet (CSP-safe)', () => {
  it('tokens.css equals tokensCss() + chartCss()', () => {
    if (process.env.LC_WRITE_TOKENS === '1') writeFileSync(file, generatedTokensCss());
    expect(existsSync(file)).toBe(true);
    expect(readFileSync(file, 'utf8')).toBe(generatedTokensCss());
  });
  it('index.css imports it, and nothing calls the runtime injectors', () => {
    const css = readFileSync(resolve(__dirname, '../app/index.css'), 'utf8');
    expect(css).toMatch(/@import ['"]\.\.\/design-system\/tokens\.css['"];/);
    const main = readFileSync(resolve(__dirname, '../app/main.tsx'), 'utf8');
    expect(main).not.toMatch(/applyTokens\(\)/);
    const common = readFileSync(resolve(__dirname, 'charts/common.tsx'), 'utf8');
    expect(common).not.toMatch(/ensureChartStyles\(\)/);
  });
});
