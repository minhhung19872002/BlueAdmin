import { Button, Space, Spin } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { usePatchCard, useUserCard } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';

/** A product's card for one user (contract 5.1), drawn from its field descriptors. */
export function ProductCardTab({ me, userId, product, name, adminCenterUrl, createdAt }: { me: Me; userId: string; product: string; name: string; adminCenterUrl: string | null; createdAt: string | null }) {
  const { t } = useTranslation();
  const card = useUserCard(userId, product);
  const patch = usePatchCard(userId, product);
  if (card.isPending) return <Spin />;
  if (card.isError) return <ErrorView error={card.error} onRetry={() => void card.refetch()} />;
  const d = card.data;
  return (
    <Space orientation="vertical" className="ba-full">
      {d.card.ok && d.card.value ? (
        <DescriptorForm
          keepAs={`card:${userId}:${product}`}
          doc={d.card.value}
          canEdit={d.canEdit}
          locale={me.locale}
          timeZone={me.timeZone}
          onSave={(values, etag) => patch.mutateAsync({ values, etag })}
        />
      ) : (
        <SourceState result={d.card} systemName={name} createdAt={createdAt} onRetry={() => void card.refetch()} />
      )}
      {adminCenterUrl && (
        <Button href={adminCenterUrl} target="_blank" rel="noopener noreferrer">
          {t('state.openProductAdmin', { system: name })}
        </Button>
      )}
    </Space>
  );
}
