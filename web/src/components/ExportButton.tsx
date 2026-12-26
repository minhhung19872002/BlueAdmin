import { useRef, useState, type MouseEvent, type ReactNode } from 'react';
import { App, Button } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { apiFile } from '../api/client';
import { saveBlob } from '../lib/download';
import { errorText } from './Gated';

/**
 * Downloads a file the server makes. It stays a link (open in a new tab, copy the address), but a plain click fetches the file,
 * so a refusal is a message on this page and not raw JSON in place of it.
 */
export function ExportButton({ href, children }: { href: string; children: ReactNode }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [loading, setLoading] = useState(false);
  const running = useRef(false);

  const save = async () => {
    if (running.current) return;
    running.current = true;
    setLoading(true);
    try {
      const file = await apiFile(href);
      saveBlob(file.blob, file.name);
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      running.current = false;
      setLoading(false);
    }
  };

  const onClick = (e: MouseEvent<HTMLElement>) => {
    if (e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
    e.preventDefault();
    void save();
  };

  return (
    <Button icon={<DownloadOutlined />} href={href} loading={loading} aria-busy={loading} onClick={onClick}>
      {children}
    </Button>
  );
}
