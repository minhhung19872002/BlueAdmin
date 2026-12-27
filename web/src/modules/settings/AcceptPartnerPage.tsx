import { useEffect, useRef, useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Input, Space, Spin, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { ApiError, signInUrl } from '../../api/client';
import { usePartnerAdmin, type PartnerInvitation } from '../../api/partners';
import { useWhen } from '../../app/when';
import { Fact, Facts } from '../../components/Facts';
import { errorText } from '../../components/Gated';
import { codeOf, dropPartnerCode, keptPartnerCode } from '../../lib/partnerCode';

/**
 * "Accept & authorize" of a partner's invitation (docs/11 M-208): who asks, for which roles and for how long; the admin may leave roles out.
 * BlueID wants a recent sign-in with MFA for it, and the code waits in this tab meanwhile.
 */
export function AcceptPartnerPage({ canAccept }: { canAccept: boolean }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const { moment } = useWhen();
  const navigate = useNavigate();
  const admin = usePartnerAdmin();
  const [code, setCode] = useState(keptPartnerCode);
  const [typed, setTyped] = useState('');
  const [found, setFound] = useState<PartnerInvitation>();
  const [roles, setRoles] = useState<string[]>([]);
  const [error, setError] = useState<unknown>();
  const asked = useRef('');
  const { mutateAsync: look, isPending } = admin.look;

  useEffect(() => {
    if (!code || !canAccept || asked.current === code) return;
    asked.current = code;
    look(code).then(
      (i) => {
        setFound(i);
        setRoles(i.roles);
        setError(undefined);
      },
      (e: unknown) => {
        dropPartnerCode();
        setError(e);
        setCode('');
      },
    );
  }, [code, canAccept, look]);

  const leave = () => {
    dropPartnerCode();
    navigate('/settings/partners');
  };
  const accept = async () => {
    try {
      await admin.accept.mutateAsync({ code, roles, partnerName: found!.partnerName });
      void message.success(t('partners.acceptedDone', { name: found!.partnerName }));
      leave();
    } catch (e) {
      const again = e instanceof ApiError && (e.code === 'reauth_required' || e.code === 'partner_mfa_required');
      if (again) {
        try {
          sessionStorage.setItem('ba-partner-code', code);
        } catch {
          // Without storage the link is opened again after the sign-in.
        }
        window.location.assign(`${signInUrl(undefined, true)}&mfa=true`);
      } else void message.error(errorText(t, e));
    }
  };
  const decline = () =>
    modal.confirm({
      title: t('partners.declineTitle', { name: found!.partnerName }),
      content: t('partners.declineBody'),
      okText: t('partners.decline'),
      cancelText: t('home.cancel'),
      onOk: () =>
        admin.decline.mutateAsync({ code, partnerName: found!.partnerName }).then(
          () => {
            void message.success(t('partners.declined'));
            leave();
          },
          (e: unknown) => void message.error(errorText(t, e)),
        ),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('partners.acceptTitle')}
      </Typography.Title>
      {!canAccept ? (
        <Alert type="warning" showIcon title={t('partners.acceptWho')} />
      ) : found ? (
        <Space orientation="vertical" size="large" className="ba-full">
          <Typography.Paragraph>{t('partners.acceptIntro', { name: found.partnerName })}</Typography.Paragraph>
          <Facts>
            <Fact label={t('partners.col.partner')}>{found.partnerName}</Fact>
            <Fact label={t('partners.domain')}>{found.partnerDomain ?? t('partners.noDomain')}</Fact>
            <Fact label={t('partners.col.name')}>{found.name}</Fact>
            <Fact label={t('partners.duration')}>{t('partners.days', { count: found.days })}</Fact>
            <Fact label={t('partners.linkUntil')}>{moment(found.expiresAt)}</Fact>
          </Facts>
          <Form layout="vertical">
            <Form.Item label={t('partners.acceptRoles')} extra={t('partners.acceptRolesHelp')}>
              <Checkbox.Group className="ba-stack" value={roles} onChange={(v) => setRoles(v)} options={found.roles.map((r) => ({ value: r, label: t(`roles.name.${r}`, { defaultValue: r }) }))} />
            </Form.Item>
          </Form>
          <Alert type="info" showIcon title={t('partners.acceptNote')} />
          <Space wrap>
            <Button type="primary" disabled={roles.length === 0} loading={admin.accept.isPending} onClick={() => void accept()}>
              {t('partners.accept')}
            </Button>
            <Button onClick={decline}>{t('partners.decline')}</Button>
            <Button type="text" onClick={leave}>
              {t('home.cancel')}
            </Button>
          </Space>
        </Space>
      ) : isPending ? (
        <Spin />
      ) : (
        <Form layout="vertical" onFinish={() => setCode(codeOf(typed))}>
          {error !== undefined && <Alert type="error" showIcon role="alert" className="ba-gap" title={errorText(t, error)} />}
          <Form.Item label={t('partners.link')} extra={t('partners.pasteHelp')}>
            <Input value={typed} onChange={(e) => setTyped(e.target.value)} aria-label={t('partners.link')} autoComplete="off" />
          </Form.Item>
          <Button type="primary" htmlType="submit" disabled={!codeOf(typed)}>
            {t('common.next')}
          </Button>
        </Form>
      )}
    </div>
  );
}
