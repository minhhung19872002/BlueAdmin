import { useEffect, useMemo, useRef, useState } from 'react';
import { Alert, App, Button, Checkbox, Drawer, Space, Spin, Steps, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useOffboardingPlan, useOffboardingPreview, useOffboardingRun, type OffboardingInput, type OffboardingStep, type PreviewItem } from '../../api/products';
import { DescriptorForm, checkField, toWire } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { reasonText } from '../../lib/reasonText';
import { toggleStep } from '../../lib/offboardingSelection';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { OperationProgress } from './OperationProgress';

type Params = Record<string, Record<string, unknown>>;

const convertStep = 'convertToShared';

/** Offboarding wizard (spec 6.2.7): choose steps → preview (dry run) → run in background with a result per step. */
export function OffboardingWizard({ me, userId, onClose }: { me: Me; userId: string; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const { message, modal } = App.useApp();
  const plan = useOffboardingPlan(userId);
  const preview = useOffboardingPreview(userId);
  const run = useOffboardingRun(userId);
  const [step, setStep] = useState(0);
  const [selected, setSelected] = useState<Set<string>>(new Set());
  const [params, setParams] = useState<Params>({});
  const [previewItems, setPreviewItems] = useState<PreviewItem[]>([]);
  const [operationId, setOperationId] = useState<string | null>(null);
  const [owner, setOwner] = useState<Record<string, unknown>>({});
  const d = plan.data;
  const guard = useDiscardGuard(onClose);
  const seen = useRef(new Set<string>());

  const productSteps = useMemo(
    () => (d?.products ?? []).flatMap((p) => (p.steps.value ?? []).map((s) => ({ product: p.product, name: p.name, step: s, key: `${p.product}:${s.id}` }))),
    [d],
  );

  useEffect(() => {
    if (!d) return;
    // The plan can be read again ("Try again" on a product that did not answer): only steps not seen before get their defaults, the
    // admin's choices stay.
    const first = seen.current.size === 0;
    const fresh = (key: string) => !seen.current.has(key);
    const newSteps = productSteps.filter((x) => fresh(x.key));
    const chosen = [
      ...d.directory.filter((x) => fresh(`ID:${x.id}`) && x.defaultSelected && x.capability.available).map((x) => `ID:${x.id}`),
      ...newSteps.filter((x) => x.step.defaultSelected).map((x) => x.key),
    ];
    setSelected((s) => new Set([...s, ...chosen]));
    // The mailbox's owner after conversion starts as the manager (BlueID 8.6 keeps the manager when none is given).
    if (first) setOwner({ owner: d.managerId ? { id: d.managerId, displayName: d.managerName ?? undefined } : null });
    // Suggested values (e.g. the manager) come in each parameter's value (contract 6.1).
    const values = Object.fromEntries(newSteps.map((x) => [x.key, Object.fromEntries((x.step.parameters ?? []).map((f) => [f.key, f.value]))]));
    setParams((p) => ({ ...p, ...values }));
    [...d.directory.map((x) => `ID:${x.id}`), ...productSteps.map((x) => x.key)].forEach((k) => seen.current.add(k));
  }, [d, productSteps]);

  const labelOf = (key: string): string => {
    if (key.startsWith('ID:')) return t(`offboarding.directory.${key.slice(3)}`);
    const ps = productSteps.find((x) => x.key === key);
    return ps ? `${ps.name}: ${ps.step.title ?? ps.step.id}` : key;
  };

  // A rejected parameter ("<step>.<parameter>") is named by its label from the step's descriptor.
  const reasonOf = (r: Pick<PreviewItem, 'key' | 'code' | 'field'> & { message?: string | null }): string => {
    // A product's own code (e.g. "admin_center.off.no_teams") comes with its translated sentence: show that.
    if (r.code && !i18n.exists(`error.${r.code}`) && r.message) return r.message;
    if (!r.code) return r.message ?? '';
    const system = productSteps.find((x) => x.key === r.key)?.name;
    const error = reasonText(t, r.code, system);
    if (!r.field) return error;
    const paramKey = r.field.slice(r.field.indexOf('.') + 1);
    const f = productSteps.find((x) => x.key === r.key)?.step.parameters?.find((p) => p.key === paramKey);
    return t('offboarding.fieldError', { error, field: f?.label ?? paramKey });
  };

  const steps = useMemo(
    () => [
      ...(d?.directory ?? []).map((x) => ({ key: `ID:${x.id}`, requires: [], conflicts: (x.conflicts ?? []).map((c) => `ID:${c}`) })),
      ...productSteps.map((x) => ({
        key: x.key,
        requires: (x.step.requires ?? []).map((r) => `${x.product}:${r}`),
        conflicts: (x.step.conflicts ?? []).map((c) => `${x.product}:${c}`),
      })),
    ],
    [d, productSteps],
  );
  const toggle = (key: string, on: boolean) => {
    setSelected((s) => toggleStep(steps, s, key, on));
    guard.changed();
  };

  const input = (): OffboardingInput => ({
    directory: [...selected].filter((k) => k.startsWith('ID:')).map((k) => k.slice(3)),
    products: (d?.products ?? [])
      .map((p) => ({
        product: p.product,
        steps: productSteps.filter((x) => x.product === p.product && selected.has(x.key)).map((x) => ({ id: x.step.id, parameters: toWire(params[x.key] ?? {}) })),
      }))
      .filter((p) => p.steps.length > 0),
    sharedMailboxOwner: selected.has(`ID:${convertStep}`) ? ((toWire(owner).owner as string | null | undefined) ?? undefined) : undefined,
  });

  const paramErrors = productSteps
    .filter((x) => selected.has(x.key))
    .some((x) => (x.step.parameters ?? []).some((f) => checkField(f, params[x.key]?.[f.key]) !== null));

  const doPreview = async () => {
    try {
      setPreviewItems(await preview.mutateAsync(input()));
      setStep(1);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  const doRun = () => {
    const destructive = [
      ...(d?.directory ?? []).filter((x) => x.destructive && selected.has(`ID:${x.id}`)).map((x) => ({ key: `ID:${x.id}` })),
      ...productSteps.filter((x) => selected.has(x.key) && x.step.destructive),
    ];
    const go = async () => {
      try {
        const op = await run.mutateAsync(input());
        guard.clean();
        setOperationId(op.id);
        setStep(2);
      } catch (e) {
        void message.error(errorText(t, e));
      }
    };
    if (destructive.length === 0) {
      void go();
      return;
    }
    // Destructive steps lose data for good: two confirmations (contract 6.1).
    modal.confirm({
      title: t('offboarding.destructiveTitle'),
      content: destructive.map((x) => labelOf(x.key)).join(', '),
      okText: t('common.next'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () =>
        modal.confirm({
          title: t('offboarding.destructiveConfirm', { name: d?.displayName }),
          okText: t('offboarding.run'),
          okButtonProps: { danger: true },
          cancelText: t('home.cancel'),
          onOk: go,
        }),
    });
  };

  return (
    <Drawer open size={760} onClose={guard.close} title={t('offboarding.title', { name: d?.displayName ?? '' })} destroyOnHidden>
      {plan.isPending && <Spin />}
      {plan.isError && <ErrorView error={plan.error} onRetry={() => void plan.refetch()} />}
      {d && (
        <Space orientation="vertical" className="ba-full" size="large">
          <Steps current={step} className="ba-steps" items={[{ title: t('offboarding.step.choose') }, { title: t('offboarding.step.preview') }, { title: t('offboarding.step.run') }]} />
          {/* Hidden rather than taken away on the preview: "Back" then still shows the names of the people chosen. */}
          <div hidden={step !== 0}>
            <Space orientation="vertical" className="ba-full" size="large">
              <Typography.Title level={3} className="ba-h3">
                {t('systems.ID')}
              </Typography.Title>
              {d.directory.filter((x) => x.capability.available || x.capability.awaitingRequest).map((x) => (
                <div key={x.id} className="ba-vertical">
                  <Checkbox
                    checked={selected.has(`ID:${x.id}`)}
                    disabled={!x.capability.available}
                    onChange={(e) => toggle(`ID:${x.id}`, e.target.checked)}
                  >
                    {t(`offboarding.directory.${x.id}`)}
                    {x.count !== null && ` (${x.count})`} {x.destructive && <Tag color="error">{t('offboarding.irreversible')}</Tag>}
                  </Checkbox>
                  {x.id === convertStep && <Typography.Text type="secondary">{t('offboarding.convertHelp')}</Typography.Text>}
                  {x.id === convertStep && selected.has(`ID:${x.id}`) && (
                    <DescriptorFormInline
                      fields={[{ key: 'owner', type: 'user', label: t('offboarding.sharedOwner'), value: null, editable: true }]}
                      values={owner}
                      me={me}
                      onChange={(v) => {
                        setOwner(v);
                        guard.changed();
                      }}
                    />
                  )}
                  {!x.capability.available && x.capability.awaitingRequest && (
                    <Typography.Text type="secondary">{t('state.AwaitingBlueId', { request: x.capability.awaitingRequest })}</Typography.Text>
                  )}
                </div>
              ))}
              {d.products.map((p) => (
                <div key={p.product} className="ba-vertical">
                  <Typography.Title level={3} className="ba-h3">
                    {p.name}
                  </Typography.Title>
                  {!p.steps.ok && <SourceState result={p.steps} systemName={p.name} onRetry={() => void plan.refetch()} />}
                  {(p.steps.value ?? []).map((s) => {
                    const key = `${p.product}:${s.id}`;
                    return (
                      <div key={key} className="ba-vertical">
                        <Checkbox checked={selected.has(key)} onChange={(e) => toggle(key, e.target.checked)}>
                          {s.title ?? s.id} {s.destructive && <Tag color="error">{t('offboarding.destructive')}</Tag>}
                        </Checkbox>
                        {s.description && <Typography.Text type="secondary">{s.description}</Typography.Text>}
                        {selected.has(key) && (s.parameters ?? []).length > 0 && (
                          <DescriptorFormInline
                            fields={s.parameters ?? []}
                            values={params[key] ?? {}}
                            me={me}
                            onChange={(values) => {
                              setParams((all) => ({ ...all, [key]: values }));
                              guard.changed();
                            }}
                          />
                        )}
                      </div>
                    );
                  })}
                </div>
              ))}
              <Button type="primary" disabled={selected.size === 0 || paramErrors} loading={preview.isPending} onClick={() => void doPreview()}>
                {t('offboarding.preview')}
              </Button>
            </Space>
          </div>
          {step === 1 && (
            <>
              <Alert type="info" showIcon title={t('offboarding.previewHelp')} />
              <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
              <Table<PreviewItem>
                rowKey="key"
                size="small"
                pagination={false}
                dataSource={previewItems}
                columns={[
                  { title: t('operation.item'), render: (_, r) => labelOf(r.key) },
                  {
                    title: t('operation.result'),
                    dataIndex: 'status',
                    render: (v: string) => <Tag color={v === 'WOULD_SUCCEED' ? 'success' : 'error'}>{t(`offboarding.status.${v}`, { defaultValue: v })}</Tag>,
                  },
                  {
                    title: t('operation.reason'),
                    render: (_, r) => (r.request ? t('state.AwaitingBlueId', { request: r.request }) : (r.message ?? reasonOf(r))),
                  },
                ]}
              />
              </div>
              <Space>
                <Button onClick={() => setStep(0)}>{t('common.back')}</Button>
                <Button type="primary" danger loading={run.isPending} onClick={doRun}>
                  {t('offboarding.run')}
                </Button>
              </Space>
            </>
          )}
          {step === 2 && operationId && <OperationProgress id={operationId} onClose={onClose} itemLabel={(i) => labelOf(i.key)} itemReason={reasonOf} />}
        </Space>
      )}
    </Drawer>
  );
}

/** Parameters of one step, edited in place (no own save button; sent with the run). */
function DescriptorFormInline({
  fields,
  values,
  me,
  onChange,
}: {
  fields: NonNullable<OffboardingStep['parameters']>;
  values: Record<string, unknown>;
  me: Me;
  onChange: (values: Record<string, unknown>) => void;
}) {
  return (
    <DescriptorForm
      doc={{ fields: fields.map((f) => ({ ...f, value: f.key in values ? values[f.key] : f.value })) }}
      canEdit
      locale={me.locale}
      timeZone={me.timeZone}
      onDraft={(changes) => onChange({ ...values, ...changes })}
    />
  );
}
