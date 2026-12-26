import { Button, Space } from 'antd';
import { useTranslation } from 'react-i18next';

/** Previous and Next under a list of members BlueID gives a page at a time; nothing when there is one page. */
export function MemberPages({ cursors, next, busy, onChange }: { cursors: (string | null)[]; next: string | null | undefined; busy: boolean; onChange: (cursors: (string | null)[]) => void }) {
  const { t } = useTranslation();
  if (cursors.length === 1 && !next) return null;
  return (
    <Space className="ba-pager">
      <Button size="small" disabled={cursors.length === 1 || busy} onClick={() => onChange(cursors.slice(0, -1))}>
        {t('common.previous')}
      </Button>
      <Button size="small" disabled={!next || busy} onClick={() => next && onChange([...cursors, next])}>
        {t('common.next')}
      </Button>
    </Space>
  );
}
