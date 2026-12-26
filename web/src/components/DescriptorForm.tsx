import { useMemo, useState } from 'react';
import { Alert, App, Button, Input, InputNumber, List, Select, Space, Switch, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { fromZonedInput, toZonedInput } from '../lib/zonedInput';
import { ApiError, signInUrl } from '../api/client';
import { formatBytes, formatDate, formatDateTime } from '../lib/format';
import { looksSecret } from '../lib/keptForm';
import { useUnsaved } from '../lib/unsavedForms';
import { errorText } from './Gated';
import { useKeptForm } from './KeptForm';
import { UserPicker } from './UserPicker';

// Field descriptors of the admin contract (docs/05-hop-dong-quan-tri.md 3.3). BlueAdmin draws by descriptor; labels come translated from
// the product (contract 3.2), never as HTML.

export interface FieldOption {
  value: string;
  labelKey?: string;
  label?: string;
}

export interface FieldDescriptor {
  key: string;
  type: string;
  labelKey?: string;
  label?: string;
  description?: string | null;
  value: unknown;
  editable: boolean;
  required?: boolean | null;
  group?: string | null;
  sensitive?: boolean;
  deepLink?: string | null;
  constraints?: Constraints | null;
}

/** A product may leave out a member or write it as null: no such limit (contract 3.3). */
interface Constraints {
  min?: number | null;
  max?: number | null;
  maxLength?: number | null;
  minLength?: number | null;
  pattern?: string | null;
  options?: FieldOption[] | null;
  maxItems?: number | null;
}

export interface DescriptorDoc {
  etag?: string;
  groups?: { key: string; label?: string }[];
  sections?: { key: string; label?: string }[];
  fields?: FieldDescriptor[];
  links?: { key: string; label?: string; url?: string }[];
  status?: { state: string; label?: string };
  title?: string;
}

const editableTypes = new Set(['string', 'text', 'bool', 'int', 'bytes', 'percent', 'enum', 'enumMulti', 'email', 'emails', 'url', 'date', 'datetime', 'duration', 'user', 'users']);
const gib = 1024 ** 3;

interface Person {
  id: string;
  displayName?: string;
}

const asPeople = (v: unknown): Person[] => (Array.isArray(v) ? (v as Person[]) : v && typeof v === 'object' ? [v as Person] : []);

/** The names of chosen people, kept with them: after a fresh sign-in the picker has not seen them. */
const named = (v: unknown) => asPeople(v).map((p) => ({ value: p.id, label: p.displayName ?? p.id }));

/** A pattern this browser cannot read is left to the product, which checks every value again. */
function matchesPattern(pattern: string, v: string): boolean {
  try {
    return new RegExp(`^(?:${pattern})$`).test(v);
  } catch {
    return true;
  }
}

/** Client-side check before sending; the product checks again (contract 3.4). Returns an error code or null. */
export function checkField(f: FieldDescriptor, v: unknown): string | null {
  const empty = v === null || v === undefined || v === '' || (Array.isArray(v) && v.length === 0);
  if (empty) return f.required ? 'field_required' : null;
  const c = f.constraints ?? {};
  if (typeof v === 'number') {
    if (typeof c.min === 'number' && v < c.min) return 'field_invalid';
    if (typeof c.max === 'number' && v > c.max) return 'field_invalid';
  }
  if (typeof v === 'string') {
    if (typeof c.maxLength === 'number' && v.length > c.maxLength) return 'field_invalid';
    if (typeof c.minLength === 'number' && v.length < c.minLength) return 'field_invalid';
    if (c.pattern && !matchesPattern(c.pattern, v)) return 'field_invalid';
    if (f.type === 'email' && !/^[^\s@]+@[^\s@]+$/.test(v)) return 'field_invalid';
    if (f.type === 'url' && !/^https:\/\/\S+$/.test(v)) return 'field_invalid';
  }
  if (Array.isArray(v) && typeof c.maxItems === 'number' && v.length > c.maxItems) return 'field_invalid';
  return null;
}

/** Renders a descriptor document (user card, org settings, offboarding parameters) and saves changed fields with its ETag. */
export function DescriptorForm({
  doc,
  canEdit,
  locale,
  timeZone,
  onSave,
  onDraft,
  keepAs = '',
}: {
  doc: DescriptorDoc;
  canEdit: boolean;
  locale: string;
  timeZone: string;
  onSave?: (values: Record<string, unknown>, etag: string) => Promise<unknown>;
  /** Without a save button: reports each change at once (offboarding parameters). */
  onDraft?: (changes: Record<string, unknown>) => void;
  /** Names this form among those whose edits are kept across a fresh sign-in; one name per product and person. */
  keepAs?: string;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const draft = useKeptForm<Record<string, unknown>>(`fields:${keepAs}`);
  const [changes, setChanges] = useState<Record<string, unknown>>(() => {
    // The product may have changed its fields meanwhile: only those that can still be edited come back.
    const open = new Set(canEdit && keepAs ? (doc.fields ?? []).filter((f) => f.editable && editableTypes.has(f.type)).map((f) => f.key) : []);
    return Object.fromEntries(Object.entries(draft.kept ?? {}).filter(([k]) => open.has(k)));
  });
  const [saving, setSaving] = useState(false);
  // The field the product refused at the last save, until it is changed.
  const [refused, setRefused] = useState<{ key: string; code: string } | null>(null);
  const fields = useMemo(() => doc.fields ?? [], [doc.fields]);
  const groups = doc.groups ?? doc.sections ?? [];
  const groupKeys = [...groups.map((g) => g.key), ...fields.map((f) => f.group ?? '').filter((k) => !groups.some((g) => g.key === k))];
  const uniqueGroups = groupKeys.filter((k, i) => groupKeys.indexOf(k) === i);
  const errors = Object.fromEntries(
    Object.entries(onDraft ? Object.fromEntries(fields.map((f) => [f.key, f.value])) : changes)
      .flatMap(([k, v]) => fields.filter((f) => f.key === k).map((f) => [k, checkField(f, v)] as const))
      .filter(([, e]) => e !== null),
  );
  const dirty = Object.keys(changes).length > 0;
  useUnsaved(dirty);

  const save = async () => {
    if (!onSave || !doc.etag) return;
    setSaving(true);
    setRefused(null);
    try {
      await onSave(changes, doc.etag);
      setChanges({});
      draft.done();
      void message.success(t('common.saved'));
    } catch (e) {
      if (e instanceof ApiError && e.code === 'reauth_required') {
        const safe = Object.entries(changes).filter(([k, v]) => typeof v !== 'string' || !looksSecret(k));
        if (keepAs) draft.keep(Object.fromEntries(safe), safe.length < Object.keys(changes).length);
        window.location.assign(signInUrl(undefined, true));
        return;
      }
      if (e instanceof ApiError && fields.some((f) => f.key === e.field)) setRefused({ key: e.field!, code: e.code });
      void message.error(errorText(t, e));
    } finally {
      setSaving(false);
    }
  };

  const value = (f: FieldDescriptor) => (f.key in changes ? changes[f.key] : f.value);
  const set = (f: FieldDescriptor, v: unknown) => {
    if (onDraft) {
      onDraft({ [f.key]: v });
      return;
    }
    if (refused?.key === f.key) setRefused(null);
    const same = JSON.stringify(v) === JSON.stringify(f.value);
    setChanges((c) => {
      const next = { ...c };
      if (same) delete next[f.key];
      else next[f.key] = v;
      return next;
    });
  };

  return (
    <Space orientation="vertical" className="ba-full" size="middle">
      {canEdit && keepAs && draft.notice}
      {doc.status && <Tag>{doc.status.label ?? doc.status.state}</Tag>}
      {uniqueGroups.map((g) => {
        const inGroup = fields.filter((f) => (f.group ?? '') === g);
        if (inGroup.length === 0) return null;
        const label = groups.find((x) => x.key === g)?.label;
        return (
          <div key={g || '_'} role="group" aria-label={label ?? undefined}>
            {label && (
              <Typography.Title level={3} className="ba-h3">
                {label}
              </Typography.Title>
            )}
            <div className="ba-vertical">
              {inGroup.map((f) => (
                <FieldRow
                  key={f.key}
                  field={f}
                  value={value(f)}
                  editable={canEdit && f.editable && editableTypes.has(f.type)}
                  error={errors[f.key] ?? (refused?.key === f.key ? refused.code : null)}
                  locale={locale}
                  timeZone={timeZone}
                  onChange={(v) => set(f, v)}
                />
              ))}
            </div>
          </div>
        );
      })}
      {(doc.links ?? []).filter((l) => l.url).length > 0 && (
        <Space wrap>
          {(doc.links ?? [])
            .filter((l) => l.url)
            .map((l) => (
              <Typography.Link key={l.key} href={l.url} target="_blank" rel="noopener noreferrer">
                {l.label ?? l.key}
              </Typography.Link>
            ))}
        </Space>
      )}
      {canEdit && onSave && (
        <Space>
          <Button type="primary" disabled={!dirty || Object.keys(errors).length > 0} loading={saving} onClick={() => void save()}>
            {t('common.save')}
          </Button>
          <Button disabled={!dirty} onClick={() => { setChanges({}); setRefused(null); draft.done(); }}>
            {t('home.cancel')}
          </Button>
        </Space>
      )}
    </Space>
  );
}

function FieldRow({
  field: f,
  value,
  editable,
  error,
  locale,
  timeZone,
  onChange,
}: {
  field: FieldDescriptor;
  value: unknown;
  editable: boolean;
  error: string | null;
  locale: string;
  timeZone: string;
  onChange: (v: unknown) => void;
}) {
  const { t } = useTranslation();
  const id = `fd-${f.key}`;
  const label = f.label ?? f.key;
  const c = f.constraints ?? {};
  const options = (c.options ?? []).map((o) => ({ value: o.value, label: o.label ?? o.value }));

  const readOnly = (): React.ReactNode => {
    if (value === null || value === undefined || value === '') return <Typography.Text type="secondary">{t('common.none')}</Typography.Text>;
    switch (f.type) {
      case 'bool':
        return t(value ? 'common.yes' : 'common.no');
      case 'bytes':
        return formatBytes(Number(value), locale);
      case 'percent':
        return `${Number(value)}%`;
      case 'date':
        return formatDate(String(value), locale, timeZone);
      case 'datetime':
        return formatDateTime(String(value), locale, timeZone);
      case 'duration':
        return t('common.seconds', { count: Number(value) });
      case 'enum':
        return options.find((o) => o.value === value)?.label ?? String(value);
      case 'enumMulti':
      case 'emails':
        return (value as string[]).map((v) => <Tag key={v}>{options.find((o) => o.value === v)?.label ?? v}</Tag>);
      case 'user':
      case 'users':
        return asPeople(value).map((p) => <Tag key={p.id}>{p.displayName ?? p.id}</Tag>);
      case 'list':
        return (
          <List
            size="small"
            bordered
            dataSource={Array.isArray(value) ? (value as { id: string; label: string; detail?: string }[]) : []}
            renderItem={(i) => <List.Item>{i.detail ? `${i.label} — ${i.detail}` : i.label}</List.Item>}
          />
        );
      case 'info':
        return <Typography.Paragraph>{String(value)}</Typography.Paragraph>;
      default:
        return typeof value === 'object' ? JSON.stringify(value) : String(value);
    }
  };

  const input = (): React.ReactNode => {
    switch (f.type) {
      case 'text':
        return <Input.TextArea id={id} rows={3} maxLength={c.maxLength ?? undefined} value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value)} />;
      case 'bool':
        return <Switch id={id} checked={!!value} onChange={onChange} />;
      case 'int':
      case 'percent':
        return <InputNumber id={id} min={c.min ?? (f.type === 'percent' ? 0 : undefined)} max={c.max ?? (f.type === 'percent' ? 100 : undefined)} precision={0} value={value as number | null} onChange={onChange} />;
      case 'bytes':
        return (
          <InputNumber
            id={id}
            min={0}
            addonAfter="GB"
            value={value === null || value === undefined ? null : Number(value) / gib}
            onChange={(v) => onChange(v === null ? null : Math.round(Number(v) * gib))}
          />
        );
      case 'duration':
        return <InputNumber id={id} min={c.min ?? 0} max={c.max ?? undefined} precision={0} addonAfter={t('common.secondsUnit')} value={value as number | null} onChange={onChange} />;
      case 'enum':
        return <Select id={id} className="ba-full" options={options} value={value as string | null} onChange={onChange} allowClear={!f.required} />;
      case 'enumMulti':
        return <Select id={id} mode="multiple" className="ba-full" options={options} value={(value as string[]) ?? []} onChange={onChange} />;
      case 'emails':
        return <Select id={id} mode="tags" className="ba-full" value={(value as string[]) ?? []} onChange={onChange} tokenSeparators={[',', ' ']} />;
      case 'date':
        return <Input id={id} type="date" value={(value as string) ?? ''} onChange={(e) => onChange(e.target.value || null)} />;
      case 'datetime':
        return (
          <Input
            id={id}
            type="datetime-local"
            value={toZonedInput(value ? String(value) : null, timeZone)}
            onChange={(e) => onChange(fromZonedInput(e.target.value, timeZone))}
          />
        );
      case 'user':
        return (
          <UserPicker
            label={label}
            value={asPeople(value)[0]?.id}
            initialOptions={asPeople(f.value).map((p) => ({ value: p.id, label: p.displayName ?? p.id }))}
            labels={named(value)}
            onChange={() => undefined}
            onChangeOptions={([p]) => onChange(p ? { id: p.value, displayName: p.label } : null)}
          />
        );
      case 'users':
        return (
          <UserPicker
            multiple
            label={label}
            value={asPeople(value).map((p) => p.id)}
            initialOptions={asPeople(f.value).map((p) => ({ value: p.id, label: p.displayName ?? p.id }))}
            labels={named(value)}
            onChange={() => undefined}
            onChangeOptions={(people) => onChange(people.map((p) => ({ id: p.value, displayName: p.label })))}
          />
        );
      default:
        return (
          <Input
            id={id}
            type={f.type === 'email' ? 'email' : f.type === 'url' ? 'url' : 'text'}
            maxLength={c.maxLength ?? undefined}
            value={(value as string) ?? ''}
            onChange={(e) => onChange(e.target.value === '' ? null : e.target.value)}
          />
        );
    }
  };

  return (
    <div className="ba-field">
      <label htmlFor={id} className="ba-field-label">
        {label}
        {f.required && <span aria-hidden> *</span>}
        {f.sensitive && <Tag className="ba-gap-inline">{t('fields.sensitive')}</Tag>}
      </label>
      {f.description && <Typography.Text type="secondary">{f.description}</Typography.Text>}
      <div>{editable ? input() : readOnly()}</div>
      {error && <Alert type="error" showIcon title={t(`error.${error}`, { defaultValue: t('error.generic', { code: error }) })} />}
      {f.deepLink && (
        <Typography.Link href={f.deepLink} target="_blank" rel="noopener noreferrer">
          {t('fields.openInProduct')}
        </Typography.Link>
      )}
    </div>
  );
}

/** Values to send for "user"/"users" fields: only ids (contract 3.3). */
export function toWire(values: Record<string, unknown>): Record<string, unknown> {
  return Object.fromEntries(
    Object.entries(values).map(([k, v]) => [
      k,
      Array.isArray(v) && v.every((x) => x && typeof x === 'object' && 'id' in x) ? v.map((x: Person) => x.id) : v && typeof v === 'object' && !Array.isArray(v) && 'id' in v ? (v as Person).id : v,
    ]),
  );
}
