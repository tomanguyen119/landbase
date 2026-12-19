import { useQuery } from '@tanstack/react-query';
import { useEffect } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useParams } from 'react-router';
import { Card, EmptyState, ErrorState, Loading, PageHeader } from '../design-system';
import { GUIDES, helpBase, isGuide } from '../platform/help/guides';
import { Markdown } from '../platform/help/markdown';

/** ADR-098: shows one user guide (static file /help/{slug}.md, copied from docs/user-guide at build time) inside the user's shell. */
export function HelpPage() {
  const { t } = useTranslation();
  const { slug = 'index' } = useParams();
  const { pathname, hash } = useLocation();
  const base = helpBase(pathname);
  const known = isGuide(slug);
  const q = useQuery({
    queryKey: ['help', slug],
    enabled: known,
    staleTime: Infinity,
    queryFn: async ({ signal }) => {
      const res = await fetch(`/help/${slug}.md`, { signal });
      if (!res.ok) throw new Error(t('help.notFound'));
      return res.text();
    },
  });
  // Scroll to the anchor once the guide is on screen.
  useEffect(() => {
    if (q.data && hash) document.getElementById(decodeURIComponent(hash.slice(1)))?.scrollIntoView();
  }, [q.data, hash]);
  const title = GUIDES.find((g) => g.slug === slug)?.title ?? t('help.title');
  return (
    <>
      <PageHeader title={title} actions={slug !== 'index' ? <Link className="text-sm text-primary underline" to={`${base}/index`}>{t('help.index')}</Link> : undefined} />
      <Card className="p-4 md:p-6">
        {!known ? <EmptyState>{t('help.notFound')}</EmptyState>
          : q.isLoading ? <Loading />
            : q.isError ? <ErrorState error={q.error} onRetry={() => void q.refetch()} />
              : <Markdown source={q.data ?? ''} helpBase={base} />}
      </Card>
    </>
  );
}
