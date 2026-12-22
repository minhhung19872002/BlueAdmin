import { Breadcrumb } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useLocation } from 'react-router-dom';
import type { NavItem } from '../api/me';

/** "Home › Active users" above each page, as in the Microsoft 365 admin center. On an item's own page the list becomes a link back. */
export function PageTrail({ page }: { page?: NavItem }) {
  const { t } = useTranslation();
  const { pathname } = useLocation();
  if (!page || page.path === '/') return null;
  const name = t(`nav.${page.key}`);
  return (
    <Breadcrumb
      aria-label={t('nav.trail')}
      className="ba-trail"
      items={[
        { title: <Link to="/">{t('nav.home')}</Link> },
        { title: pathname === page.path ? <span aria-current="page">{name}</span> : <Link to={page.path}>{name}</Link> },
      ]}
    />
  );
}
