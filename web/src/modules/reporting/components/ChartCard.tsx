import { BarChart3, Table2 } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { cx, IconButton } from '../../../design-system';

/** Same header geometry for every chart card of the reporting screens (home, cash flow, targets, dashboard widgets). */
export const chartCardCls = 'flex min-w-0 flex-col rounded-lg border border-line bg-surface shadow-card';

export function ChartCardHeader({ title, subtitle, actions }: { title: ReactNode; subtitle?: ReactNode; actions?: ReactNode }) {
  return (
    <header className="flex items-start justify-between gap-2 px-4 pb-1 pt-3">
      <div className="min-w-0">
        <h3 className="truncate text-sm font-semibold text-ink">{title}</h3>
        {subtitle && <p className="truncate text-caption text-ink-muted">{subtitle}</p>}
      </div>
      {actions && <div className="flex shrink-0 items-center gap-0.5">{actions}</div>}
    </header>
  );
}

/**
 * Chart card (candidate for promotion to the design system): title + source / period line, actions, and – when `table` is given – a
 * chart ⇄ table switch (every chart keeps a table view, ADR-077). The body has a fixed height so the layout does not jump while loading.
 */
export function ChartCard({ title, subtitle, actions, table, children, bodyClassName = 'h-64', className, footer }: {
  title: ReactNode; subtitle?: ReactNode; actions?: ReactNode; table?: ReactNode; children: ReactNode; bodyClassName?: string;
  className?: string; footer?: ReactNode;
}) {
  const { t } = useTranslation();
  const [showTable, setShowTable] = useState(false);
  return (
    <section className={cx(chartCardCls, className)} aria-label={typeof title === 'string' ? title : undefined}>
      <ChartCardHeader title={title} subtitle={subtitle} actions={(
        <>
          {actions}
          {table && (
            <IconButton size="sm" variant="ghost" pressed={showTable} label={showTable ? t('dashboards.showChart') : t('dashboards.showTable')}
              icon={showTable ? <BarChart3 aria-hidden /> : <Table2 aria-hidden />} onClick={() => setShowTable((v) => !v)} />
          )}
        </>
      )} />
      <div className={cx('min-h-0 px-4 pb-4 pt-1', bodyClassName)}>{showTable && table ? <div className="h-full overflow-auto">{table}</div> : children}</div>
      {footer && <footer className="border-t border-line px-4 py-2 text-caption text-ink-muted">{footer}</footer>}
    </section>
  );
}
