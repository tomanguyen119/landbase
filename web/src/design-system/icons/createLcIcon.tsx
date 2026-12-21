import { forwardRef, type ComponentType, type ForwardRefExoticComponent, type RefAttributes, type SVGProps } from 'react';
import type { LcIconData } from './paths';

/**
 * LandCore icon props: every SVG attribute plus
 *  - size        width/height in px (default 24; a Tailwind h-/w- class overrides it, as with lucide)
 *  - tone        "mono" (default): one colour, currentColor; "brand": the accent strokes / shapes take the brand gold
 *                (CSS var --lc-icon-accent, default rgb(var(--gold))) – for hero, empty-state and marketing use
 *  - title       accessible name; without it the icon is decorative (aria-hidden)
 *  - strokeWidth default 1.75 (the family is drawn for 1.5–2)
 */
export type LcIconProps = Omit<SVGProps<SVGSVGElement>, 'ref'> & { size?: number | string; tone?: 'mono' | 'brand'; title?: string };
export type LcIcon = ForwardRefExoticComponent<LcIconProps & RefAttributes<SVGSVGElement>> & { readonly iconName: string };

/** Any icon component the shell chrome accepts (LandCore icons and lucide icons both fit). */
export type IconComponent = ComponentType<{ className?: string; 'aria-hidden'?: boolean | 'true' | 'false' }>;

export const LC_ICON_ACCENT = 'var(--lc-icon-accent, rgb(var(--gold, 201 163 95)))';

export function createLcIcon(iconName: string, data: LcIconData): LcIcon {
  const Icon = forwardRef<SVGSVGElement, LcIconProps>(function LcIcon(
    { size = 24, tone = 'mono', title, strokeWidth = 1.75, className, children, ...rest }, ref,
  ) {
    const accent = tone === 'brand' ? LC_ICON_ACCENT : 'currentColor';
    return (
      <svg
        ref={ref}
        xmlns="http://www.w3.org/2000/svg"
        width={size}
        height={size}
        viewBox="0 0 24 24"
        fill="none"
        stroke="currentColor"
        strokeWidth={strokeWidth}
        strokeLinecap="round"
        strokeLinejoin="round"
        focusable="false"
        aria-hidden={title ? undefined : true}
        role={title ? 'img' : undefined}
        aria-label={title}
        data-lc-icon={iconName}
        className={className ? `lc-icon ${className}` : 'lc-icon'}
        {...rest}
      >
        {title && <title>{title}</title>}
        {data.b.map((d) => <path key={d} d={d} />)}
        {data.a?.map((d) => <path key={d} d={d} stroke={accent} />)}
        {data.f?.map((d) => <path key={d} d={d} stroke={accent} fill={accent} />)}
        {children}
      </svg>
    );
  });
  Icon.displayName = `Lc${iconName.charAt(0).toUpperCase()}${iconName.slice(1)}`;
  return Object.assign(Icon, { iconName });
}
