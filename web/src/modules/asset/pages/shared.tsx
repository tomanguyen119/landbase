import type { TFunction } from 'i18next';
import { Badge, type Tone } from '../../../design-system';

const tone: Record<string, Tone> = { ACTIVE: 'success', PENDING_DISPOSAL: 'warning', DISPOSED: 'neutral' };
export function AstStatus({ status, t }: { status: string; t: TFunction }) {
  return <Badge tone={tone[status] ?? 'neutral'} size="sm">{t(`ast.statusValue.${status}`, { defaultValue: status })}</Badge>;
}
