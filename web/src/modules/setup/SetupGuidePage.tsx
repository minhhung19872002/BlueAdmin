import { Alert, Button, List, Progress, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router-dom';
import { useSetupGuide } from '../../api/billing';
import { ErrorView } from '../../components/Pages';

const stateColor: Record<string, string> = { Done: 'success', Todo: 'processing', Blocked: 'default', Optional: 'default' };

/** Setup guide computed live from the sources (spec 6.6). */
export function SetupGuidePage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const guide = useSetupGuide();
  if (guide.isError) return <ErrorView error={guide.error} onRetry={() => void guide.refetch()} />;
  const d = guide.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.setup.guide')}
      </Typography.Title>
      {d && <Progress aria-label={t('setup.progress', { done: d.done, total: d.total })} percent={Math.round((d.done / Math.max(d.total, 1)) * 100)} format={() => t('setup.progress', { done: d.done, total: d.total })} />}
      <List
        loading={guide.isFetching}
        className="ba-gap"
        bordered
        dataSource={d?.steps ?? []}
        renderItem={(s) => {
          const external = !!s.url && /^https?:/.test(s.url);
          return (
            <List.Item
              actions={
                s.url && s.state !== 'Done'
                  ? [
                      external ? (
                        <Typography.Link key="go" href={s.url} target="_blank" rel="noopener noreferrer">
                          {t('setup.open')}
                        </Typography.Link>
                      ) : (
                        <Button key="go" type="link" onClick={() => navigate(s.url!)}>
                          {t('setup.open')}
                        </Button>
                      ),
                    ]
                  : []
              }
            >
              <List.Item.Meta
                title={t(`setup.step.${s.key}.title`)}
                description={
                  <>
                    {t(`setup.step.${s.key}.help`, { detail: s.detail ?? '' })}
                    {s.request && <Alert className="ba-gap" type="info" showIcon message={t('state.AwaitingBlueId', { request: s.request, system: t('systems.ID') })} />}
                  </>
                }
              />
              <Tag color={stateColor[s.state] ?? 'warning'}>{t(`setup.state.${s.state}`, { defaultValue: s.state })}</Tag>
            </List.Item>
          );
        }}
      />
    </div>
  );
}
