import { useEffect, type ComponentProps } from 'react';
import { Button, Result } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router-dom';
import { ApiError, signInUrl } from '../api/client';

/**
 * A whole page that is only a result (signed out, sign-in failed, not found, no access): its title is the page's heading and
 * names the browser tab (WCAG 2.4.2, 2.4.6) — Ant Design's Result draws the title as a plain div.
 */
function ResultPage({ title, ...rest }: Omit<ComponentProps<typeof Result>, 'title'> & { title: string }) {
  const { t } = useTranslation();
  useEffect(() => {
    document.title = t('app.pageTitle', { page: title, app: t('app.name') });
  }, [t, title]);
  return <Result {...rest} title={<h1 className="ba-result-title">{title}</h1>} />;
}

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <ResultPage
      status="404"
      title={t('page.notFound')}
      extra={
        <Link to="/">
          <Button type="primary">{t('page.goHome')}</Button>
        </Link>
      }
    />
  );
}

export function SignedOutPage() {
  const { t } = useTranslation();
  return (
    <ResultPage
      status="info"
      title={t('page.signedOut')}
      extra={
        <Button type="primary" href={signInUrl('/')}>
          {t('page.signInAgain')}
        </Button>
      }
    />
  );
}

export function SignInErrorPage() {
  const { t } = useTranslation();
  const [params] = useSearchParams();
  const code = params.get('code') ?? '';
  return (
    <ResultPage
      status="error"
      title={t('page.signinError')}
      subTitle={t(`error.${code}`, { defaultValue: t('error.generic', { code }) })}
      extra={
        <Button type="primary" href={signInUrl('/')}>
          {t('page.signInAgain')}
        </Button>
      }
    />
  );
}

export function NoAccessPage() {
  const { t } = useTranslation();
  return <ResultPage status="403" title={t('page.noAccess')} />;
}

/** Error with a stable code: the message comes from the translation files, never from the server text. */
export function ErrorView({ error, onRetry }: { error: unknown; onRetry?: () => void }) {
  const { t } = useTranslation();
  const code = error instanceof ApiError ? error.code : 'network_error';
  return (
    <Result
      status="warning"
      title={t('error.title')}
      subTitle={t(`error.${code}`, { defaultValue: t('error.generic', { code }) })}
      extra={onRetry ? <Button onClick={onRetry}>{t('app.retry')}</Button> : undefined}
    />
  );
}
