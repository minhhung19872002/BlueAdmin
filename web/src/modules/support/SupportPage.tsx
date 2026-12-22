import { useState } from 'react';
import { Button, Drawer, Segmented, Space, Typography } from 'antd';
import { DownloadOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useSupportList, type SupportRequest } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { SupportThread } from './SupportThread';
import { NewRequestForm } from './NewRequestForm';
import { SupportTable } from './SupportTable';

/** Support requests of the organization (spec 6.10). */
export function SupportPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { id } = useParams();
  const [status, setStatus] = useState('open');
  // Service request history (A-091): who opened it, and the same rows as CSV.
  const [mine, setMine] = useState(false);
  const filter = { status, ...(mine ? { mine: 'true' } : {}) };
  const [creating, setCreating] = useState(false);
  const list = useSupportList(false, filter);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.support')}
      </Typography.Title>
      {/* Segmented, not Tabs: Tabs add an overflow button inside the tablist on a narrow screen (axe). */}
      <Segmented className="ba-gap ba-pivot" aria-label={t('support.filterLabel')} value={status} onChange={(v) => setStatus(v)} options={['open', 'closed', 'all'].map((k) => ({ value: k, label: t(`support.filter.${k}`) }))} />
      <div className="ba-command-row">
      <Space className="ba-toolbar ba-commands" wrap size={4}>
        {can(me, 'SupportWrite') && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('support.new')}
          </Button>
        )}
        <Button icon={<DownloadOutlined />} href={`/api/support/requests/export?${new URLSearchParams(filter).toString()}`}>
          {t('support.export')}
        </Button>
      </Space>
        <Segmented
          aria-label={t('support.createdBy')}
          value={mine ? 'me' : 'anyone'}
          onChange={(v) => setMine(v === 'me')}
          options={['anyone', 'me'].map((k) => ({ value: k, label: t(`support.createdBy_${k}`) }))}
        />
      </div>
      {list.isError && <ErrorView error={list.error} onRetry={() => void list.refetch()} />}
      <SupportTable me={me} rows={list.data ?? []} loading={list.isFetching} onOpen={(r) => navigate(`/support/${r.id}`)} />
      {id && <SupportThread me={me} id={id} operator={false} onClose={() => navigate('/support')} />}
      {creating && <NewRequestDrawer me={me} onClose={() => setCreating(false)} onCreated={(r) => navigate(`/support/${r.id}`)} />}
    </div>
  );
}

function NewRequestDrawer({ me, onClose, onCreated }: { me: Me; onClose: () => void; onCreated: (r: SupportRequest) => void }) {
  const { t } = useTranslation();
  return (
    <Drawer open size={640} title={t('support.new')} onClose={onClose} destroyOnHidden>
      <NewRequestForm
        me={me}
        onCreated={(r) => {
          onClose();
          onCreated(r);
        }}
      />
    </Drawer>
  );
}

