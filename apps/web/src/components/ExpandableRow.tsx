import { useCallback, useState, type ReactNode } from "react";

/**
 * A table row that slides open under the row it belongs to, and slides shut again.
 *
 * The height is measured, not guessed, so the content may grow after it opens (the
 * candidates arrive a few seconds after the panel does) and that growth is animated
 * too. The children stay mounted until the closing transition has finished.
 */
export function ExpandableRow({
  open,
  columns,
  children,
}: {
  open: boolean;
  columns: number;
  children: ReactNode;
}) {
  const [mounted, setMounted] = useState(open);
  const [height, setHeight] = useState(0);

  if (open && !mounted) setMounted(true);

  const measure = useCallback((element: HTMLDivElement) => {
    const observer = new ResizeObserver(() => setHeight(element.offsetHeight));
    observer.observe(element);
    return () => observer.disconnect();
  }, []);

  if (!mounted) return null;

  return (
    <tr className="expandable-row">
      <td colSpan={columns}>
        <div
          className="expandable"
          style={{ height: open ? height : 0 }}
          onTransitionEnd={(event) => {
            if (open || event.target !== event.currentTarget) return;
            setMounted(false);
            setHeight(0);
          }}
        >
          <div ref={measure} className="expandable-content">
            {children}
          </div>
        </div>
      </td>
    </tr>
  );
}
