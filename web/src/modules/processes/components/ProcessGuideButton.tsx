import { lazy, Suspense, useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useLocation } from 'react-router';
import { Drawer, Loading, focusRing } from '../../../design-system';
import { useProcessCatalog } from '../../../domain-ui/processes/catalogLoader';
import { LcProcess } from '../../../design-system/icons';

const ProcessGuidePanel = lazy(async () => ({ default: (await import('./ProcessGuidePanel')).ProcessGuidePanel }));

/**
 * "Sơ đồ nghiệp vụ" in the internal top bar (ADR-121): shown only when the catalogue has a process for the current route; opens a drawer
 * with the process diagram and the Business Process Guide. The diagram is documentation – visible to every internal user; the "Mở màn hình"
 * links inside follow the user's menu permissions.
 */
export function ProcessGuideButton() {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  const catalog = useProcessCatalog();
  const matches = useMemo(() => catalog?.processesForRoute(pathname) ?? [], [catalog, pathname]);
  const [open, setOpen] = useState(false);
  useEffect(() => { setOpen(false); }, [pathname]);
  if (matches.length === 0) return null;
  return (
    <>
      <button type="button" onClick={() => setOpen(true)} aria-haspopup="dialog" aria-expanded={open} aria-label={t('processes.guide.button')}
        title={t('processes.guide.button')}
        className={`flex h-9 items-center gap-1.5 rounded-md px-2 text-sm transition-colors duration-fast sm:px-2.5 ${focusRing}`}>
        <LcProcess className="h-4 w-4" aria-hidden />
        <span className="hidden lg:inline" aria-hidden>{t('processes.guide.button')}</span>
      </button>
      <Drawer open={open} onClose={() => setOpen(false)} title={t('processes.guide.title')} description={t('processes.guide.description')} size="lg">
        <Suspense fallback={<Loading label={t('processes.guide.loading')} />}>
          {open && <ProcessGuidePanel processes={matches} />}
        </Suspense>
      </Drawer>
    </>
  );
}
