import { Button, Drawer, Table, Typography } from 'antd';
import type { ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router-dom';
import { UnsavedFormsProvider, useUnsavedForms } from '../lib/unsavedForms';

export interface Setting {
  key: string;
  title: string;
  description: string;
  content: ReactNode;
  /** The panel was closed: whatever was not saved is given up. */
  onClosed?: () => void;
}

/**
 * A page of settings as in the admin center's Org settings: name and description, and the setting itself in a panel. The open
 * setting is in the address (?setting=…), so search results and links lead straight to it.
 */
export function SettingsList({ label, items }: { label: string; items: Setting[] }) {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const open = items.find((i) => i.key === params.get('setting'));
  const show = (key?: string) =>
    setParams((p) => {
      const next = new URLSearchParams(p);
      if (key) next.set('setting', key);
      else next.delete('setting');
      return next;
    });
  const forms = useUnsavedForms(() => {
    open?.onClosed?.();
    show();
  });
  return (
    <>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={label}>
        <Table<Setting>
          rowKey="key"
          size="middle"
          pagination={false}
          dataSource={items}
          columns={[
            {
              title: t('settings.list.name'),
              dataIndex: 'title',
              render: (v: string, s) => (
                <Button type="link" className="ba-link-cell" aria-haspopup="dialog" onClick={() => show(s.key)}>
                  {v}
                </Button>
              ),
            },
            { title: t('settings.list.description'), dataIndex: 'description', render: (v: string) => <Typography.Text type="secondary">{v}</Typography.Text> },
          ]}
        />
      </div>
      <Drawer open={!!open} size={720} title={open?.title} onClose={forms.close} destroyOnHidden>
        {open && (
          <div className="ba-page ba-setting">
            <Typography.Paragraph type="secondary">{open.description}</Typography.Paragraph>
            <UnsavedFormsProvider value={forms.report}>{open.content}</UnsavedFormsProvider>
          </div>
        )}
      </Drawer>
    </>
  );
}
