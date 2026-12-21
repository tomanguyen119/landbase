/**
 * Semantic tokens only (08 §2, ADR-108): values live in CSS variables generated from src/design-system/tokens.ts (light in :root, dark in .dark).
 * Scales below extend Tailwind's defaults (nothing is removed); radius sm/md/lg/xl are re-valued to the LandCore scale.
 */
const v = (name) => `rgb(var(--${name}) / <alpha-value>)`;
const inter = ['Inter Variable', 'Inter', 'system-ui', '-apple-system', 'Segoe UI', 'Roboto', 'Helvetica Neue', 'Arial', 'sans-serif'];
/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  darkMode: 'class',
  theme: {
    extend: {
      colors: {
        canvas: v('canvas'),
        surface: { DEFAULT: v('surface'), 2: v('surface-2'), elevated: v('surface-elevated') },
        line: { DEFAULT: v('line'), strong: v('line-strong') },
        ink: { DEFAULT: v('ink'), muted: v('ink-muted'), subtle: v('ink-subtle') },
        primary: { DEFAULT: v('primary'), dark: v('primary-dark'), soft: v('primary-soft') },
        'on-primary': v('on-primary'),
        'on-navy': v('on-navy'),
        'on-danger': v('on-danger'),
        focus: v('focus'),
        link: v('link'),
        navy: v('navy'),
        gold: v('gold'),
        teal: v('teal'),
        'map-accent': { DEFAULT: v('map-accent'), soft: v('map-accent-soft'), fg: v('map-accent-fg') },
        success: { DEFAULT: v('success'), soft: v('success-soft'), fg: v('success-fg') },
        warning: { DEFAULT: v('warning'), soft: v('warning-soft'), fg: v('warning-fg') },
        danger: { DEFAULT: v('danger'), soft: v('danger-soft'), fg: v('danger-fg') },
        info: { DEFAULT: v('info'), soft: v('info-soft'), fg: v('info-fg') },
        ai: { DEFAULT: v('ai'), soft: v('ai-soft') },
        signed: { DEFAULT: v('signed'), soft: v('signed-soft'), fg: v('signed-fg') },
        overlay: v('overlay'),
      },
      // Inter for everything (Sora retired as display face, ADR-108); font-display kept as an alias so existing classes still work.
      fontFamily: { display: inter, sans: inter, mono: inter },
      // mono = Inter too (ui-polish 2026-12): codes render with tabular, slashed-zero figures via index.css, not a second typeface.
      // Type scale: [size, { lineHeight, letterSpacing, fontWeight }]. Line heights ≥ 1.33 so stacked Vietnamese diacritics (Ễ, Ấ, Ộ) never clip.
      fontSize: {
        display: ['2.25rem', { lineHeight: '3rem', letterSpacing: '-0.022em', fontWeight: '600' }],
        title: ['1.5rem', { lineHeight: '2rem', letterSpacing: '-0.017em', fontWeight: '600' }],
        'title-sm': ['1.25rem', { lineHeight: '1.75rem', letterSpacing: '-0.012em', fontWeight: '600' }],
        headline: ['1.0625rem', { lineHeight: '1.5rem', letterSpacing: '-0.006em', fontWeight: '600' }],
        body: ['0.875rem', { lineHeight: '1.375rem' }],
        callout: ['0.8125rem', { lineHeight: '1.25rem' }],
        caption: ['0.75rem', { lineHeight: '1.125rem' }],
        footnote: ['0.6875rem', { lineHeight: '1rem', letterSpacing: '0.01em' }],
      },
      borderRadius: { sm: '6px', md: '10px', lg: '14px', xl: '20px' },
      boxShadow: { card: 'var(--shadow-card)', popover: 'var(--shadow-popover)', overlay: 'var(--shadow-overlay)' },
      transitionDuration: { fast: 'var(--duration-fast, 120ms)', base: 'var(--duration-base, 200ms)', slow: 'var(--duration-slow, 320ms)' },
      transitionTimingFunction: {
        standard: 'var(--ease-standard, cubic-bezier(0.2, 0, 0, 1))',
        emphasized: 'var(--ease-emphasized, cubic-bezier(0.3, 0, 0, 1))',
        exit: 'var(--ease-exit, cubic-bezier(0.4, 0, 1, 1))',
      },
      keyframes: {
        'lc-fade-in': { from: { opacity: '0' }, to: { opacity: '1' } },
        'lc-scale-in': { from: { opacity: '0', transform: 'scale(0.97)' }, to: { opacity: '1', transform: 'scale(1)' } },
        'lc-slide-in-right': { from: { transform: 'translateX(100%)' }, to: { transform: 'translateX(0)' } },
        'lc-slide-in-left': { from: { transform: 'translateX(-100%)' }, to: { transform: 'translateX(0)' } },
        'lc-slide-in-bottom': { from: { transform: 'translateY(100%)' }, to: { transform: 'translateY(0)' } },
        'lc-toast-in': { from: { opacity: '0', transform: 'translateY(8px)' }, to: { opacity: '1', transform: 'translateY(0)' } },
      },
      animation: {
        'fade-in': 'lc-fade-in 200ms cubic-bezier(0.2, 0, 0, 1)',
        'scale-in': 'lc-scale-in 200ms cubic-bezier(0.2, 0, 0, 1)',
        'slide-in-right': 'lc-slide-in-right 320ms cubic-bezier(0.3, 0, 0, 1)',
        'slide-in-left': 'lc-slide-in-left 320ms cubic-bezier(0.3, 0, 0, 1)',
        'slide-in-bottom': 'lc-slide-in-bottom 320ms cubic-bezier(0.3, 0, 0, 1)',
        'toast-in': 'lc-toast-in 200ms cubic-bezier(0.2, 0, 0, 1)',
      },
      zIndex: { popover: '60', toast: '70' },
    },
  },
  plugins: [],
};
