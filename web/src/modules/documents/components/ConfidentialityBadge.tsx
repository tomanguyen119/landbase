import { Lock } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Badge, type Tone } from '../../../design-system';

const TONES: Record<string, Tone> = { INTERNAL: 'neutral', PII: 'warning', LEGAL_CONFIDENTIAL: 'danger' };

/** Confidentiality class of a document (INTERNAL / PII / LEGAL_CONFIDENTIAL) as a badge; the class itself is enforced by the server. */
export function ConfidentialityBadge({ value }: { value: string }) {
  const { t } = useTranslation();
  const tone = TONES[value] ?? 'neutral';
  return (
    <Badge tone={tone} size="sm" icon={value !== 'INTERNAL' ? <Lock className="h-3 w-3" aria-hidden /> : undefined}>
      {t(`docLib.cls.${value}`, { defaultValue: value })}
    </Badge>
  );
}
