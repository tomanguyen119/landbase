import { useMemo, type ReactNode } from 'react';
import qrcode from 'qrcode-generator';

/**
 * Renders text as a QR code: SVG (crisp at any size), dark modules on white with the standard quiet zone. With `center` (e.g. the logo
 * mark) the code uses error-correction level H so the covered middle (< 8 % of the area) still decodes.
 */
export function QrCode({ value, size = 208, label, color = '#0B1F3B', center }: {
  value: string; size?: number; label: string; color?: string; center?: ReactNode;
}) {
  const { path, n } = useMemo(() => {
    const qr = qrcode(0, center ? 'H' : 'M');
    qr.addData(value, 'Byte');
    qr.make();
    const count = qr.getModuleCount();
    let d = '';
    for (let r = 0; r < count; r++) for (let c = 0; c < count; c++) if (qr.isDark(r, c)) d += `M${c + 4} ${r + 4}h1v1h-1z`;
    return { path: d, n: count + 8 };
  }, [value, center]);
  return (
    <span className="relative inline-block" style={{ width: size, height: size }}>
      <svg role="img" aria-label={label} viewBox={`0 0 ${n} ${n}`} width={size} height={size} shapeRendering="crispEdges" className="block rounded-lg bg-white">
        <rect width={n} height={n} fill="#fff" />
        <path d={path} fill={color} />
      </svg>
      {center && (
        <span aria-hidden className="absolute left-1/2 top-1/2 flex -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-md bg-white p-1"
          style={{ width: size * 0.22, height: size * 0.22 }}>
          {center}
        </span>
      )}
    </span>
  );
}
