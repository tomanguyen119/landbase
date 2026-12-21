import { useEffect, useState } from 'react';

/**
 * The process catalogue is loaded on demand (its own chunk), so the internal shell – which needs it only to know whether the current
 * screen has a "Sơ đồ nghiệp vụ" – stays small.
 */
export type ProcessCatalog = typeof import('../../platform/processes/catalog');

let cache: ProcessCatalog | null = null;
let pending: Promise<ProcessCatalog> | null = null;

export function loadProcessCatalog(): Promise<ProcessCatalog> {
  pending ??= import('../../platform/processes/catalog').then((m) => (cache = m));
  return pending;
}

/** The catalogue, or null while it loads (or if the chunk failed to load – the feature then stays hidden). */
export function useProcessCatalog(): ProcessCatalog | null {
  const [catalog, setCatalog] = useState<ProcessCatalog | null>(cache);
  useEffect(() => {
    if (catalog) return;
    let alive = true;
    loadProcessCatalog().then((c) => { if (alive) setCatalog(c); }, () => { pending = null; });
    return () => { alive = false; };
  }, [catalog]);
  return catalog;
}
