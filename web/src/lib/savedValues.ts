import { useEffect, useRef } from 'react';
import type { FormInstance } from 'antd';

type Values = Record<string, unknown>;

const isGroup = (v: unknown): v is Values => typeof v === 'object' && v !== null && Object.getPrototypeOf(v) === Object.prototype;
const same = (a: unknown, b: unknown) => JSON.stringify(a ?? '') === JSON.stringify(b ?? '');

/** Only the fields of a form that differ from what is saved, inside groups too. An empty field and one never set are the same. */
export function changedValues(form: object, saved: object | null | undefined): Values {
  const out: Values = {};
  for (const [k, v] of Object.entries(form)) {
    const old = (saved as Values | null | undefined)?.[k];
    if (isGroup(v)) {
      const inner = changedValues(v, isGroup(old) ? old : null);
      if (Object.keys(inner).length > 0) out[k] = inner;
    } else if (!same(v, old)) out[k] = v;
  }
  return out;
}

/** What to put in a form when the saved values changed from `before` to `now`: the fields the admin has not changed. */
export function untouchedValues(form: object, before: object | null | undefined, now: object | null | undefined): Values {
  const out: Values = {};
  for (const [k, v] of Object.entries((now ?? {}) as Values)) {
    const typed = (form as Values)[k];
    const old = (before as Values | null | undefined)?.[k];
    if (isGroup(v)) {
      const inner = untouchedValues(isGroup(typed) ? typed : {}, isGroup(old) ? old : null, v);
      if (Object.keys(inner).length > 0) out[k] = inner;
    } else if (!same(v, old) && same(typed, old)) out[k] = v;
  }
  return out;
}

/**
 * A form that is open while newer saved values arrive: fields nobody touched show them. Otherwise they would look changed,
 * and saving another field would put the old values back.
 */
export function useFollowSaved<T extends object>(form: FormInstance<T>, saved: T) {
  const shown = useRef(saved);
  useEffect(() => {
    const before = shown.current;
    if (before === saved) return;
    shown.current = saved;
    form.setFieldsValue(untouchedValues(form.getFieldsValue(true) as T, before, saved) as Parameters<typeof form.setFieldsValue>[0]);
  }, [form, saved]);
}
