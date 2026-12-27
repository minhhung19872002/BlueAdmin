import { Breadcrumb } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useLocation, useMatch } from 'react-router-dom';
import type { NavItem } from '../api/me';

/** "Home › Active users" above each page, as in the Microsoft 365 admin center. On an item's own page the list becomes a link back. */
export function PageTrail({ page }: { page?: NavItem }) {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  // Items with a page of their own, not a panel over the list, are the last step.
  const domain = useMatch('/setup/domains/:item')?.params.item;
  const service = useMatch('/settings/services/:item')?.params.item;
  const category = useMatch('/reports/adoption/:item')?.params.item;
  if (!page || page.path === '/') return null;
  const name = t(`nav.${page.key}`);
  const item = domain ?? (service && t(`systems.${service}`, { defaultValue: service })) ?? (category && t(`adoption.cat.${category}`, { defaultValue: category }));
  return (
    <Breadcrumb
      aria-label={t('nav.trail')}
      className="ba-trail"
      items={[
        { title: <Link to="/">{t('nav.home')}</Link> },
        { title: pathname === page.path || page.key === 'settings.services' && !service ? <span aria-current="page">{name}</span> : <Link to={page.path}>{name}</Link> },
        ...(item ? [{ title: <span aria-current="page">{item}</span> }] : []),
      ]}
    />
  );
}
