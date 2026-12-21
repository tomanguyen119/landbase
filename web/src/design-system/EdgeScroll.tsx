import { ChevronRight } from 'lucide-react';
import { useCallback, useEffect, useRef, useState, type HTMLAttributes } from 'react';

const cx = (...c: Array<string | false | null | undefined>) => c.filter(Boolean).join(' ');

/**
 * A one-row strip that scrolls sideways on narrow screens (inventory colour lens, legend chips). While more content lies to the right the
 * edge fades over 3rem and a small round chevron sits on it, so the cut reads as "kéo thêm" rather than clipped; the fade moves to the left
 * edge once scrolled and disappears at the end. Where the content fits (or wraps on wider screens) nothing is drawn.
 */
export function EdgeScroll({ className, wrapperClassName, children, ...rest }: HTMLAttributes<HTMLDivElement> & { wrapperClassName?: string }) {
  const ref = useRef<HTMLDivElement>(null);
  const [edges, setEdges] = useState({ start: false, end: false });
  const measure = useCallback(() => {
    const el = ref.current;
    if (!el) return;
    const more = el.scrollWidth - el.clientWidth;
    setEdges({ start: more > 1 && el.scrollLeft > 4, end: more > 1 && el.scrollLeft < more - 4 });
  }, []);
  useEffect(() => {
    measure();
    const el = ref.current;
    if (!el || typeof ResizeObserver === 'undefined') return;
    const ro = new ResizeObserver(measure);
    ro.observe(el);
    for (const c of Array.from(el.children)) ro.observe(c);
    return () => ro.disconnect();
  }, [measure, children]);
  const mask = edges.start || edges.end
    ? `linear-gradient(to right, ${edges.start ? 'transparent 0, #000 2rem' : '#000 0'}, ${edges.end ? '#000 calc(100% - 3rem), transparent 100%' : '#000 100%'})`
    : undefined;
  return (
    <div className={cx('relative min-w-0', wrapperClassName)}>
      <div ref={ref} onScroll={measure} className={cx('lb-scroll overflow-x-auto', className)} style={mask ? { maskImage: mask, WebkitMaskImage: mask } : undefined} {...rest}>
        {children}
      </div>
      {edges.end && (
        <button type="button" tabIndex={-1} aria-hidden
          onClick={() => ref.current?.scrollBy({ left: ref.current.clientWidth * 0.7, behavior: 'smooth' })}
          className="absolute right-0 top-1/2 flex h-11 w-11 -translate-y-1/2 items-center justify-center">
          <span className="flex h-6 w-6 items-center justify-center rounded-full border border-line bg-surface text-ink-muted shadow-sm">
            <ChevronRight className="h-3.5 w-3.5" />
          </span>
        </button>
      )}
    </div>
  );
}
