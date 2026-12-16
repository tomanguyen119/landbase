import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, resolve, dirname } from 'node:path';
import { describe, expect, it } from 'vitest';

// 08 §8.1: modules/a never imports modules/b; platform, design-system and domain-ui never import modules.
const src = resolve(__dirname);
const files = (dir: string): string[] =>
  readdirSync(dir).flatMap((n) => {
    const p = join(dir, n);
    return statSync(p).isDirectory() ? files(p) : /\.(ts|tsx)$/.test(n) ? [p] : [];
  });

const imports = (file: string) =>
  [...readFileSync(file, 'utf8').matchAll(/(?:from\s+|import\()\s*'(\.[^']+)'/g)].map((m) => relative(src, resolve(dirname(file), m[1]!)));

describe('frontend import boundaries', () => {
  for (const f of files(src)) {
    const rel = relative(src, f);
    const [top, mod] = rel.split(/[\\/]/);
    it(rel, () => {
      for (const target of imports(f)) {
        const [tTop, tMod] = target.split(/[\\/]/);
        if (top === 'modules' && tTop === 'modules') expect(tMod, `${rel} → ${target}`).toBe(mod);
        if (top === 'platform' || top === 'design-system' || top === 'domain-ui') expect(tTop, `${rel} → ${target}`).not.toBe('modules');
      }
    });
  }
});
