import { useEffect } from 'react';
import { Button, Space } from 'antd';
import { useTranslation } from 'react-i18next';

/**
 * Previous and Next under a list of members BlueID gives a page at a time; nothing when there is one page. `empty`: the page on screen
 * was read and has nobody, as after removing its last person; the page before is then shown.
 */
export function MemberPages({ cursors, next, busy, empty = false, onChange }: { cursors: (string | null)[]; next: string | null | undefined; busy: boolean; empty?: boolean; onChange: (cursors: (string | null)[]) => void }) {
  const { t } = useTranslation();
  const back = empty && !next && !busy && cursors.length > 1;
  useEffect(() => {
    if (back) onChange(cursors.slice(0, -1));
  }, [back, cursors, onChange]);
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
