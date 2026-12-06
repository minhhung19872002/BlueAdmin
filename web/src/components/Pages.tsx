import { Button, Result } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router-dom';
import { ApiError, signInUrl } from '../api/client';

export function NotFoundPage() {
  const { t } = useTranslation();
  return (
    <Result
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
    <Result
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
  return (
    <Result
      status="error"
      title={t('page.signinError')}
      subTitle={t('error.generic', { code: params.get('code') ?? '' })}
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
  return <Result status="403" title={t('page.noAccess')} />;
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
