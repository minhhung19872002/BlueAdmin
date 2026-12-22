import { useState } from 'react';
import { Alert, Button, Descriptions, Progress, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { runNetworkTest, type NetworkTestResult } from '../../api/network';
import { errorText } from '../../components/Gated';
import { grade, type Grade, type Metric } from '../../lib/networkTest';

const color: Record<Grade, string> = { good: 'success', fair: 'warning', poor: 'error' };
const METRICS: Metric[] = ['response', 'jitter', 'failed', 'download', 'upload'];

/**
 * Connectivity test (docs/11 M-294, the "network connectivity test" of the Microsoft 365 admin center): from this browser to BlueAdmin,
 * with the office its address belongs to. Nothing is kept.
 */
export function NetworkTest() {
  const { t, i18n } = useTranslation();
  const [percent, setPercent] = useState<number>();
  const [result, setResult] = useState<NetworkTestResult>();
  const [error, setError] = useState<unknown>();
  const number = new Intl.NumberFormat(i18n.language, { maximumFractionDigits: 1 });

  const run = async () => {
    setError(undefined);
    setResult(undefined);
    setPercent(0);
    try {
      setResult(await runNetworkTest(setPercent));
    } catch (e) {
      setError(e);
    } finally {
      setPercent(undefined);
    }
  };

  return (
    <section aria-label={t('network.test.title')} className="ba-gap">
      <Typography.Title level={2} className="ba-h3">
        {t('network.test.title')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('network.test.help')}</Typography.Paragraph>
      <Button loading={percent !== undefined} onClick={() => void run()}>
        {t(result ? 'network.test.again' : 'network.test.run')}
      </Button>
      {percent !== undefined && <Progress percent={percent} aria-label={t('network.test.title')} />}
      {error !== undefined && <Alert type="error" showIcon className="ba-gap" title={errorText(t, error)} />}
      {result && (
        <div role="status" className="ba-gap">
          <Descriptions bordered size="small" column={1}>
            <Descriptions.Item label={t('network.test.address')}>{result.address ?? t('common.none')}</Descriptions.Item>
            <Descriptions.Item label={t('network.test.office')}>{result.office ?? t('network.test.noOffice')}</Descriptions.Item>
            {METRICS.map((m) => {
              const g = grade[m](result.metrics[m]);
              return (
                <Descriptions.Item key={m} label={t(`network.test.${m}`)}>
                  {t(`network.test.unit.${m}`, { value: number.format(result.metrics[m]) })} <Tag color={color[g]}>{t(`network.test.grade.${g}`)}</Tag>
                </Descriptions.Item>
              );
            })}
          </Descriptions>
        </div>
      )}
    </section>
  );
}
