/** Semantic tokens only (08 §2): values live in CSS variables (src/design-system/tokens.css), light in :root, dark in .dark. */
const v = (name) => `rgb(var(--${name}) / <alpha-value>)`;
/** @type {import('tailwindcss').Config} */
export default {
  content: ['./index.html', './src/**/*.{ts,tsx}'],
  darkMode: 'class',
  theme: {
    extend: {
      colors: {
        canvas: v('canvas'),
        surface: { DEFAULT: v('surface'), 2: v('surface-2') },
        line: { DEFAULT: v('line'), strong: v('line-strong') },
        ink: { DEFAULT: v('ink'), muted: v('ink-muted'), subtle: v('ink-subtle') },
        primary: { DEFAULT: v('primary'), dark: v('primary-dark'), soft: v('primary-soft') },
        link: v('link'),
        navy: v('navy'),
        gold: v('gold'),
        teal: v('teal'),
        success: { DEFAULT: v('success'), soft: v('success-soft'), fg: v('success-fg') },
        warning: { DEFAULT: v('warning'), soft: v('warning-soft'), fg: v('warning-fg') },
        danger: { DEFAULT: v('danger'), soft: v('danger-soft'), fg: v('danger-fg') },
        info: { DEFAULT: v('info'), soft: v('info-soft'), fg: v('info-fg') },
        ai: { DEFAULT: v('ai'), soft: v('ai-soft') },
      },
      fontFamily: { mono: ['Inter Variable', 'Inter', 'ui-sans-serif', 'system-ui', 'sans-serif'],
        display: ['Sora Variable', 'Sora', 'Inter Variable', 'system-ui', 'sans-serif'],
        sans: ['Inter Variable', 'Inter', 'system-ui', 'Segoe UI', 'Roboto', 'sans-serif'] },
    },
  },
  plugins: [],
};
