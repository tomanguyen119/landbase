import { controlCls } from '../../../design-system';

/**
 * Inline form control look for the remaining hand-written inputs of the admin screens (formula builder, simulator, automation rules …):
 * the design-system control (focus ring, hover, invalid border) without its block / full-width layout, so existing layouts keep their width.
 */
export const inputCls = controlCls.replace('block w-full ', '');
/** Header row of the small nested tables (traces, diffs) that stay plain tables. */
export const th = 'text-left text-caption font-medium text-ink-muted';
