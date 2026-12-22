import { Collapse, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { can, type Me } from '../../api/me';

/** Short how-tos in the order a new organization needs them: who may do it, and the page where it is done. */
const GUIDES = [
  { key: 'domain', permission: 'DomainsWrite', path: '/setup/domains' },
  { key: 'users', permission: 'UsersWrite', path: '/users' },
  { key: 'licenses', permission: 'LicensesWrite', path: '/billing/licenses' },
  { key: 'groups', permission: 'GroupsWrite', path: '/groups' },
  { key: 'roles', permission: 'RolesWrite', path: '/roles' },
  { key: 'password', permission: 'UsersResetPassword', path: '/users' },
  { key: 'leaving', permission: 'UsersWrite', path: '/users' },
  { key: 'security', permission: 'SecuritySettingsWrite', path: '/settings/security' },
  { key: 'health', permission: 'HealthRead', path: '/health' },
] as const;

/** The "Learn" tab of the simplified view (docs/11 M-008). */
export function LearnTab({ me }: { me: Me }) {
  const { t } = useTranslation();
  return (
    <Collapse
      items={GUIDES.filter((g) => can(me, g.permission)).map((g) => ({
        key: g.key,
        label: t(`home.learn.${g.key}.title`),
        children: (
          <>
            <ol>
              {(t(`home.learn.${g.key}.steps`, { returnObjects: true }) as string[]).map((s) => (
                <li key={s}>
                  <Typography.Text>{s}</Typography.Text>
                </li>
              ))}
            </ol>
            <Link to={g.path}>{t(`home.learn.${g.key}.open`)}</Link>
          </>
        ),
      }))}
    />
  );
}
