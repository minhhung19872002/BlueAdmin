import { Select, Tabs } from 'antd';
import { useEffect, useLayoutEffect, useRef, useState, type ReactNode } from 'react';

export type FittingTab = { key: string; label: string; children?: ReactNode };

/**
 * Tabs while they fit the width; otherwise a labelled select. Ant Design folds tabs that do not fit into a "more" button inside
 * the tablist, which screen readers cannot use (axe aria-required-children) — on a phone, and also on a tablet or a laptop
 * with the full menu open, so the switch follows the room the tabs actually need, not a screen size.
 */
export function FittingTabs({ label, activeKey, onChange, items }: { label: string; activeKey: string; onChange: (key: string) => void; items: FittingTab[] }) {
  const box = useRef<HTMLDivElement>(null);
  // The width the tab strip needs, measured while it shows (0 = not measured yet), and the width there is.
  const [needed, setNeeded] = useState(0);
  const [width, setWidth] = useState(0);
  const labels = items.map((i) => i.label).join('\u0000');
  useEffect(() => setNeeded(0), [labels]);
  useLayoutEffect(() => {
    const el = box.current;
    if (!el) return;
    const measure = () => {
      setWidth(el.clientWidth);
      const list = el.querySelector<HTMLElement>('.ant-tabs-nav-list');
      if (list && list.scrollWidth > 0) setNeeded(list.scrollWidth + 1);
    };
    measure();
    if (typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(measure);
    observer.observe(el);
    return () => observer.disconnect();
  }, [needed]);
  const fold = needed > 0 && width > 0 && width < needed;
  const current = items.some((i) => i.key === activeKey) ? activeKey : items[0].key;
  return (
    <div ref={box}>
      {fold ? (
        <>
          <Select className="ba-view-select ba-gap" aria-label={label} value={current} onChange={onChange} options={items.map((i) => ({ value: i.key, label: i.label }))} />
          {items.find((i) => i.key === current)?.children}
        </>
      ) : (
        <Tabs activeKey={current} onChange={onChange} items={items} />
      )}
    </div>
  );
}
