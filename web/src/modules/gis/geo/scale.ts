/** Scale bar (ADR-110): ground metres per screen pixel in Web Mercator at a latitude and zoom (512-px tiles, as MapLibre renders). */
const EQUATOR_M = 40_075_016.686;
export const metersPerPixel = (lat: number, zoom: number) => (EQUATOR_M * Math.cos((lat * Math.PI) / 180)) / (512 * 2 ** zoom);

/** The longest "nice" length (1, 2, 5 × 10ⁿ m) that fits in maxPx pixels. */
export function scaleBar(mpp: number, maxPx = 120): { px: number; meters: number; label: string } {
  if (!(mpp > 0) || !Number.isFinite(mpp)) return { px: 0, meters: 0, label: '' };
  const max = mpp * maxPx;
  const pow = 10 ** Math.floor(Math.log10(max));
  const meters = [5, 2, 1].map((f) => f * pow).find((v) => v <= max) ?? pow;
  const label = meters >= 1000 ? `${(meters / 1000).toLocaleString('vi-VN')} km` : `${meters.toLocaleString('vi-VN')} m`;
  return { px: Math.round(meters / mpp), meters, label };
}
