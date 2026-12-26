import { Button, Space, Spin } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { usePatchCard, useUserCard } from '../../api/products';
import { DescriptorForm } from '../../components/DescriptorForm';
import { NotYetProvided } from '../../components/NotYetProvided';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { missingOnCard } from '../../lib/contractFeatures';

/** A product's card for one user (contract 5.1), drawn from its field descriptors. */
export function ProductCardTab({ me, userId, resource, product, name, adminCenterUrl }: { me: Me; userId: string; resource: boolean; product: string; name: string; adminCenterUrl: string | null }) {
  const { t } = useTranslation();
  const card = useUserCard(userId, product);
  const patch = usePatchCard(userId, product);
  if (card.isPending) return <Spin />;
  if (card.isError) return <ErrorView error={card.error} onRetry={() => void card.refetch()} />;
  const d = card.data;
  return (
    <Space orientation="vertical" className="ba-full">
      {d.card.ok && d.card.value ? (
        <>
        <DescriptorForm
          keepAs={`card:${userId}:${product}`}
          doc={d.card.value}
          canEdit={d.canEdit}
          locale={me.locale}
          timeZone={me.timeZone}
          onSave={(values, etag) => patch.mutateAsync({ values, etag })}
        />
        <NotYetProvided system={name} features={missingOnCard(product, resource, d.card.value.fields)} />
        </>
      ) : (
        <SourceState result={d.card} systemName={name} onRetry={() => void card.refetch()} />
      )}
      {adminCenterUrl && (
        <Button href={adminCenterUrl} target="_blank" rel="noopener noreferrer">
          {t('state.openProductAdmin', { system: name })}
        </Button>
      )}
    </Space>
  );
}
