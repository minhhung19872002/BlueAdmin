import { Alert } from 'antd';
import { useTranslation } from 'react-i18next';

/** A report that goes on past what is read: its numbers count too few people. */
export function PartialNotice({ products }: { products: string[] }) {
  const { t, i18n } = useTranslation();
  if (products.length === 0) return null;
  const list = new Intl.ListFormat(i18n.language, { type: 'conjunction' }).format(products);
  return <Alert role="status" type="warning" showIcon title={t('reports.partial', { products: list })} />;
}
