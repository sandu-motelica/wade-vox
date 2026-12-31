import { useLayoutEffect, useRef, type ReactNode } from "react";

/**
 * A section that loads. When `loading` ends, the section grows or shrinks smoothly from
 * the spinner's height to the content's, so whatever is below it slides instead of
 * jumping. The content itself fades in through the stylesheet.
 *
 * Only that one change is animated: afterwards the height is the browser's own, so
 * panels opening inside the section are not clipped or delayed.
 */
export function Reveal({ loading, children }: { loading: boolean; children: ReactNode }) {
  const box = useRef<HTMLDivElement>(null);
  const before = useRef({ loading, height: 0 });

  useLayoutEffect(() => {
    const element = box.current;
    if (!element) return;

    const height = element.offsetHeight;
    const finished = before.current.loading && !loading;

    if (finished && !window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
      element.animate(
        [
          { height: `${before.current.height}px`, overflow: "clip" },
          { height: `${height}px`, overflow: "clip" },
        ],
        { duration: 200, easing: "ease" },
      );
    }

    before.current = { loading, height };
  });

  return (
    <div ref={box} className="reveal">
      {children}
    </div>
  );
}
