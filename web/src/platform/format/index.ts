/** One formatting source for numbers and dates (08 §8.4: not through i18next). Vietnamese conventions, Asia/Ho_Chi_Minh. */
import type { TFunction } from 'i18next';
const TZ = 'Asia/Ho_Chi_Minh';
const num = new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 2 });

export const formatNumber = (v: number | null | undefined) => (v === null || v === undefined ? '—' : num.format(v));
export const formatArea = (v: number | null | undefined) => (v === null || v === undefined ? '—' : `${num.format(v)} m²`);

/** VND: integer amounts, "." thousands separator, "₫" suffix. */
export const formatVnd = (v: number | null | undefined) =>
  v === null || v === undefined ? '—' : `${new Intl.NumberFormat('vi-VN', { maximumFractionDigits: 0 }).format(v)}\u00a0₫`;

const pad = (n: number) => String(n).padStart(2, '0');

/** dd/MM/yyyy for a DateOnly ("2026-12-16") – no time-zone shift. */
export function formatDate(v: string | null | undefined) {
  if (!v) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(v);
  return m ? `${m[3]}/${m[2]}/${m[1]}` : v;
}

/** dd/MM/yyyy HH:mm in Vietnam time for a UTC instant. */
export function formatDateTime(v: string | null | undefined) {
  if (!v) return '—';
  const d = new Date(/[zZ]|[+-]\d{2}:\d{2}$/.test(v) ? v : `${v}Z`);
  if (Number.isNaN(d.getTime())) return v;
  const parts = Object.fromEntries(
    new Intl.DateTimeFormat('en-GB', { timeZone: TZ, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false })
      .formatToParts(d)
      .map((p) => [p.type, p.value]),
  );
  return `${parts.day}/${parts.month}/${parts.year} ${pad(Number(parts.hour) % 24)}:${parts.minute}`;
}

/**
 * Last resort for a code with no label: "IT_EQUIPMENT" → "It equipment", "approve" → "Approve" – never an ALL_CAPS token on screen. Known codes
 * get real labels through {@link codeLabel}; this only keeps an unknown, tenant-defined one readable.
 */
export function humanizeCode(code: string | null | undefined): string {
  if (!code) return '';
  if (!/^[A-Z0-9_.-]+$/.test(code) || !/[A-Z]{2}/.test(code)) return code;
  const s = code.replace(/[_.-]+/g, ' ').trim().toLowerCase();
  return s.charAt(0).toUpperCase() + s.slice(1);
}

/** Label of a code from the i18n table `prefix.CODE`, else the {@link humanizeCode} form: `codeLabel(t, 'project.types', p.projectType)`. */
export function codeLabel(t: TFunction, prefix: string, code: string | null | undefined): string {
  if (!code) return '—';
  return t(`${prefix}.${code}`, { defaultValue: humanizeCode(code) });
}

/**
 * A company name without its legal form, for chart legends and axes where width is short: "Công ty TNHH Thang máy Á Châu" → "Thang máy Á Châu",
 * "Công ty Cổ phần …", "Công ty CP …", "CTCP …", "Công ty TNHH MTV …". Anything else is returned as it is.
 */
export function shortCompanyName(name: string): string {
  const s = name.replace(/^\s*(?:(?:công\s+ty|cty)\s+(?:tnhh|cổ\s+phần|cp)(?:\s+(?:một\s+thành\s+viên|mtv|hai\s+thành\s+viên(?:\s+trở\s+lên)?))?|ctcp)\s+/iu, '');
  return s.length > 0 ? s : name;
}

/**
 * Aging bucket codes (receivable and payable aging, Report Studio, dashboards – thresholds are tenant settings, so the codes are built from
 * them): "NOT_DUE" → "Chưa đến hạn", "D0_30" → "0–30 ngày", "D31_60" → "31–60 ngày", "D181_PLUS" → "Trên 180 ngày",
 * "NO_DUE_DATE" → "Chưa có hạn". null for anything else.
 */
export function agingBucketLabel(code: string | null | undefined): string | null {
  if (!code) return null;
  if (code === 'NOT_DUE') return 'Chưa đến hạn';
  if (code === 'NO_DUE_DATE') return 'Chưa có hạn';
  const range = /^D(\d+)_(\d+)$/.exec(code);
  if (range) return `${range[1]}–${range[2]}\u00a0ngày`;
  const plus = /^D(\d+)_PLUS$/.exec(code);
  return plus ? `Trên ${Number(plus[1]) - 1}\u00a0ngày` : null;
}

/** How long ago a moment passed, as a bare duration ("25 phút", "3 giờ", "2 ngày"), for "quá hạn …"; null when it has not passed yet. */
export function elapsedSince(v: string | null | undefined, now: Date = new Date()): { text: string; hours: number } | null {
  if (!v) return null;
  const d = new Date(/[zZ]|[+-]\d{2}:\d{2}$/.test(v) ? v : `${v}Z`);
  const s = Math.round((now.getTime() - d.getTime()) / 1000);
  if (Number.isNaN(s) || s < 0) return null;
  const text = s < 3600 ? `${Math.max(1, Math.floor(s / 60))} phút` : s < 86400 ? `${Math.floor(s / 3600)} giờ` : `${Math.floor(s / 86400)} ngày`;
  return { text, hours: s / 3600 };
}

/** "vừa xong", "12 phút trước", "3 giờ trước", "2 ngày trước" for a UTC instant within a week; older ones as dd/MM/yyyy. */
export function formatRelative(v: string | null | undefined, now: Date = new Date()) {
  if (!v) return '—';
  const d = new Date(/[zZ]|[+-]\d{2}:\d{2}$/.test(v) ? v : `${v}Z`);
  if (Number.isNaN(d.getTime())) return v;
  const s = Math.round((now.getTime() - d.getTime()) / 1000);
  if (s < 0 || s >= 7 * 86400) return formatDateTime(v).slice(0, 10);
  if (s < 60) return 'vừa xong';
  const rtf = new Intl.RelativeTimeFormat('vi', { numeric: 'always' });
  if (s < 3600) return rtf.format(-Math.floor(s / 60), 'minute');
  if (s < 86400) return rtf.format(-Math.floor(s / 3600), 'hour');
  return rtf.format(-Math.floor(s / 86400), 'day');
}
