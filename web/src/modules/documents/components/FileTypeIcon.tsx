import {
  Banknote, Building2, File, FileArchive, FileImage, FileSignature, FileSpreadsheet, FileText, FileType, IdCard, KeyRound, LayoutTemplate, Receipt, Scale,
  type LucideIcon,
} from 'lucide-react';
import { cx } from '../../../design-system';
import { fileFamily, type FileFamily } from '../api';

const ICONS: Record<FileFamily, { icon: LucideIcon; cls: string }> = {
  image: { icon: FileImage, cls: 'bg-map-accent-soft text-map-accent-fg' },
  pdf: { icon: FileText, cls: 'bg-danger-soft text-danger-fg' },
  word: { icon: FileType, cls: 'bg-primary-soft text-primary-dark' },
  sheet: { icon: FileSpreadsheet, cls: 'bg-success-soft text-success-fg' },
  archive: { icon: FileArchive, cls: 'bg-warning-soft text-warning-fg' },
  text: { icon: FileText, cls: 'bg-surface-2 text-ink-muted' },
  other: { icon: File, cls: 'bg-surface-2 text-ink-muted' },
};

/** Icon tile for a file (from its content type / name). Decorative: the file name or title next to it names the file. */
export function FileTypeIcon({ contentType, fileName, className }: { contentType: string; fileName?: string; className?: string }) {
  const { icon: Icon, cls } = ICONS[fileFamily(contentType, fileName)];
  return (
    <span aria-hidden className={cx('inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-md', cls, className)}>
      <Icon className="h-4 w-4" />
    </span>
  );
}

const CATEGORY_ICONS: Record<string, LucideIcon> = {
  LEGAL: Scale, CONTRACT: FileSignature, IDENTITY: IdCard, PROPERTY: Building2, HANDOVER: KeyRound, TEMPLATE: LayoutTemplate,
  FINANCE: Banknote, EVIDENCE: Receipt,
};

/** Icon tile for a library row: the list API returns no file type, so the row shows its category (the file type is in the drawer). */
export function CategoryIcon({ category, className }: { category: string; className?: string }) {
  const Icon = CATEGORY_ICONS[category] ?? File;
  return (
    <span aria-hidden className={cx('inline-flex h-8 w-8 shrink-0 items-center justify-center rounded-md bg-surface-2 text-ink-muted', className)}>
      <Icon className="h-4 w-4" />
    </span>
  );
}
