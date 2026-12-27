import { useState } from 'react';
import { Button, Drawer, Segmented, Space, Typography } from 'antd';
import { PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useSupportList, type SupportRequest } from '../../api/service';
import { ExportButton } from '../../components/ExportButton';
import { ListCut } from '../../components/ListCut';
import { Loaded } from '../../components/Loaded';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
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
      <Segmented className="ba-gap ba-pivot" aria-label={t('support.filterLabel')} value={status} onChange={(v) => setStatus(v)} options={['open', 'closed', 'escalated', 'all'].map((k) => ({ value: k, label: t(`support.filter.${k}`) }))} />
      <div className="ba-command-row">
      <Space className="ba-toolbar ba-commands" wrap size={4}>
        {can(me, 'SupportWrite') && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setCreating(true)}>
            {t('support.new')}
          </Button>
        )}
        <ExportButton href={`/api/support/requests/export?${new URLSearchParams(filter).toString()}`}>
          {t('support.export')}
        </ExportButton>
      </Space>
        <Segmented
          aria-label={t('support.createdBy')}
          value={mine ? 'me' : 'anyone'}
          onChange={(v) => setMine(v === 'me')}
          options={['anyone', 'me'].map((k) => ({ value: k, label: t(`support.createdBy_${k}`) }))}
        />
      </div>
      <Loaded query={list}>
      <ListCut show={list.data?.more} text={t('support.cut', { count: list.data?.items.length })} />
      <SupportTable me={me} rows={list.data?.items ?? []} loading={list.isFetching} onOpen={(r) => navigate(`/support/${r.id}`)} />
      </Loaded>
      {id && <SupportThread me={me} id={id} operator={false} onClose={() => navigate('/support')} />}
      {creating && <NewRequestDrawer me={me} onClose={() => setCreating(false)} onCreated={(r) => navigate(`/support/${r.id}`)} />}
    </div>
  );
}

function NewRequestDrawer({ me, onClose, onCreated }: { me: Me; onClose: () => void; onCreated: (r: SupportRequest) => void }) {
  const { t } = useTranslation();
  const guard = useDiscardGuard(onClose);
  return (
    <Drawer open size={640} title={t('support.new')} onClose={guard.close} destroyOnHidden>
      <NewRequestForm
        me={me}
        onChanged={guard.changed}
        onCreated={(r) => {
          guard.done();
          onCreated(r);
        }}
      />
    </Drawer>
  );
}

