import type { ReactNode } from 'react';

/** What a detail panel says about one thing, with the link that changes it underneath — the "Account" tab of the Microsoft 365 admin center. */
export function Facts({ items, children }: { items?: { key: string; label: string; children: ReactNode }[]; children?: ReactNode }) {
  return (
    <dl className="ba-facts">
      {items?.map((i) => (
        <Fact key={i.key} label={i.label}>
          {i.children}
        </Fact>
      ))}
      {children}
    </dl>
  );
}

export function Fact({ label, action, wide, children }: { label: string; action?: ReactNode; wide?: boolean; children: ReactNode }) {
  return (
    <div className={wide ? 'ba-fact ba-fact-wide' : 'ba-fact'}>
      <dt>{label}</dt>
      <dd>
        <div>{children}</div>
        {action && <div className="ba-fact-action">{action}</div>}
      </dd>
    </div>
  );
}
