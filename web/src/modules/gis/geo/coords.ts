/**
 * Coordinate input (ADR-110): WGS 84 longitude / latitude typed as decimal degrees ("21.0285", "-105,85") or degrees-minutes-seconds
 * (21°01'42.6"N, "105 51 15 E"). Only parsing and range checks – nothing is converted between coordinate systems. Projected values such as
 * VN-2000 metres (e.g. 585000) are refused as out of range instead of being guessed.
 */
export type Axis = 'lat' | 'lon';
export type AngleError = 'EMPTY' | 'FORMAT' | 'RANGE' | 'MINUTES' | 'SECONDS' | 'HEMISPHERE';
export type AngleResult = { ok: true; value: number } | { ok: false; error: AngleError };

const LIMIT: Record<Axis, number> = { lat: 90, lon: 180 };
const HEMI: Record<Axis, string> = { lat: 'NS', lon: 'EW' };

export function parseAngle(input: string, axis: Axis): AngleResult {
  let s = input.trim().toUpperCase();
  if (!s) return { ok: false, error: 'EMPTY' };
  let sign = 1;
  const hemi = /^([NSEW])\s*|\s*([NSEW])$/.exec(s);
  if (hemi) {
    const h = (hemi[1] ?? hemi[2])!;
    if (!HEMI[axis].includes(h)) return { ok: false, error: 'HEMISPHERE' };
    if (h === 'S' || h === 'W') sign = -1;
    s = s.replace(/^[NSEW]\s*|\s*[NSEW]$/, '');
  }
  if (s.startsWith('-')) {
    if (hemi) return { ok: false, error: 'FORMAT' };
    sign = -sign;
    s = s.slice(1).trim();
  } else if (s.startsWith('+')) s = s.slice(1).trim();
  // Decimal comma (vi-VN) → dot; then split degrees / minutes / seconds on symbols or spaces.
  const parts = s.replace(/,/g, '.').split(/\s*(?:°|º|'|′|"|″|''|\s)\s*/).filter((p) => p !== '');
  if (parts.length === 0 || parts.length > 3 || !parts.every((p) => /^\d+(?:\.\d+)?$/.test(p))) return { ok: false, error: 'FORMAT' };
  const [d, m = 0, sec = 0] = parts.map(Number) as [number, number?, number?];
  if (parts.length > 1 && !Number.isInteger(d)) return { ok: false, error: 'FORMAT' };
  if (parts.length > 2 && !Number.isInteger(m)) return { ok: false, error: 'FORMAT' };
  if (m >= 60) return { ok: false, error: 'MINUTES' };
  if (sec >= 60) return { ok: false, error: 'SECONDS' };
  const value = sign * (d + m / 60 + sec / 3600);
  if (Math.abs(value) > LIMIT[axis]) return { ok: false, error: 'RANGE' };
  return { ok: true, value };
}

export type PairResult = { ok: true; lon: number; lat: number } | { ok: false; error: AngleError };

/**
 * A "latitude, longitude" pair in that order (as most map apps show it), separated by ";", ", " or a lone "," between dot-decimals.
 * Hemisphere letters are honoured; a pair whose first value is out of latitude range is refused rather than silently swapped.
 */
export function parseLatLonPair(input: string): PairResult {
  const s = input.trim();
  if (!s) return { ok: false, error: 'EMPTY' };
  let parts: string[] | null = null;
  if (s.includes(';')) parts = s.split(';');
  else if (/,\s+/.test(s)) parts = s.split(/,\s+/);
  else if (/^[^,]+,[^,]+$/.test(s)) parts = s.split(',');
  else {
    const tokens = s.split(/\s+/);
    if (tokens.length === 2) parts = tokens;
  }
  if (!parts || parts.length !== 2) return { ok: false, error: 'FORMAT' };
  const lat = parseAngle(parts[0]!, 'lat');
  if (!lat.ok) return lat;
  const lon = parseAngle(parts[1]!, 'lon');
  if (!lon.ok) return lon;
  return { ok: true, lat: lat.value, lon: lon.value };
}

/** Looks like a coordinate pair rather than a parcel code / address (digits, signs, degree marks, separators only). */
export const looksLikeCoordinates = (s: string) => /^[\s\d.,;°º'′"″+\-NSEWnsew]+$/.test(s.trim()) && /\d/.test(s) && parseLatLonPair(s).ok;

const dd = new Intl.NumberFormat('vi-VN', { minimumFractionDigits: 6, maximumFractionDigits: 6 });
/** Decimal degrees with six decimals (≈ 0,1 m), vi-VN decimal comma. */
export const formatDegrees = (v: number) => dd.format(v);

/** 21°01'42,6"N style. */
export function formatDms(v: number, axis: Axis): string {
  const h = axis === 'lat' ? (v < 0 ? 'S' : 'N') : v < 0 ? 'W' : 'E';
  const a = Math.abs(v);
  let d = Math.floor(a);
  let m = Math.floor((a - d) * 60);
  let s = Math.round(((a - d) * 60 - m) * 60 * 10) / 10;
  if (s >= 60) { s = 0; m += 1; }
  if (m >= 60) { m = 0; d += 1; }
  return `${d}°${String(m).padStart(2, '0')}'${s.toLocaleString('vi-VN', { minimumFractionDigits: 1, maximumFractionDigits: 1 })}"${h}`;
}
