import { Button, List, Spin, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useGroupParts, type GroupPart } from '../../api/groups';
import type { Source } from '../../api/users';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { formatBytes } from '../../lib/format';

const colors: Record<string, string> = { PROVISIONED: 'success', PENDING: 'processing' };

/** What the products opened for a collaboration group (docs/11 M-104): the shared mailbox, the chat space and the site. */
export function GroupParts({ id, me }: { id: string; me: Me }) {
  const { t } = useTranslation();
  const q = useGroupParts(id);
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const status = (p: Source<GroupPart>, name: string) => {
    if (p.state === 'NotFound') return <Tag>{t('groups.parts.none')}</Tag>;
    if (!p.ok || !p.value) return <SourceState result={p} systemName={name} onRetry={() => void q.refetch()} />;
    // A product that knows the group but not the contract for collaboration groups says no state.
    if (!p.value.state) return <Tag>{t('groups.parts.unsupported')}</Tag>;
    return <Tag color={colors[p.value.state]}>{t(`groups.parts.state.${p.value.state}`, { defaultValue: p.value.state })}</Tag>;
  };
  return (
    <>
      <Typography.Paragraph type="secondary">{t('groups.parts.help')}</Typography.Paragraph>
      <List
        bordered
        size="small"
        dataSource={q.data}
        renderItem={({ product, name, part }) => (
          <List.Item
            actions={
              part.value?.url
                ? [
                    <Button key="open" size="small" type="link" href={part.value.url} target="_blank" rel="noreferrer" aria-label={t('groups.parts.openName', { product: name })}>
                      {t('groups.parts.open')}
                    </Button>,
                  ]
                : []
            }
          >
            <List.Item.Meta
              title={t(`groups.parts.kind.${product}`, { product: name })}
              description={part.value?.storageUsed != null && t('groups.parts.storage', { size: formatBytes(part.value.storageUsed, me.locale) })}
            />
            {status(part, name)}
          </List.Item>
        )}
      />
    </>
  );
}
