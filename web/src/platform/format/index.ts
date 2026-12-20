/** One formatting source for numbers and dates (08 §8.4: not through i18next). Vietnamese conventions, Asia/Ho_Chi_Minh. */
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
