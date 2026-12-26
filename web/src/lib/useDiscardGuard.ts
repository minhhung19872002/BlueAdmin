import { useCallback, useEffect, useRef } from 'react';
import { App } from 'antd';
import { useTranslation } from 'react-i18next';

/**
 * A drawer or dialog with a form: closing it (outside click, Escape, the cross, Cancel) asks first once something was typed.
 * `changed` goes to the form's onValuesChange, `close` to the drawer; `done` closes without asking, after the form was saved;
 * `clean` is for a form that was saved but stays open.
 */
export function useDiscardGuard(onClose: () => void) {
  const { t } = useTranslation();
  const { modal } = App.useApp();
  const dirty = useRef(false);
  const question = useRef<{ destroy: () => void } | null>(null);
  const changed = useCallback(() => {
    dirty.current = true;
  }, []);
  const clean = useCallback(() => {
    dirty.current = false;
  }, []);
  // The form is gone (saved, or another page): so is the question.
  useEffect(() => () => question.current?.destroy(), []);
  const done = () => {
    dirty.current = false;
    // Asked while the save was still running: there is nothing left to discard.
    question.current?.destroy();
    question.current = null;
    onClose();
  };
  const close = () => {
    if (!dirty.current) return onClose();
    if (question.current) return;
    question.current = modal.confirm({
      title: t('common.discardTitle'),
      content: t('common.discardBody'),
      okText: t('common.discard'),
      okButtonProps: { danger: true },
      cancelText: t('common.keepEditing'),
      onOk: done,
      onCancel: () => {
        question.current = null;
      },
    });
  };
  return { changed, clean, close, done };
}
