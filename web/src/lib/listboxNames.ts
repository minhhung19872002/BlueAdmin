import i18n from '../i18n';
import { nameParts } from './partNames';

/**
 * Ant Design's Select (rc-select) renders its option list as role="listbox" without a name, and keeps a hidden copy after the
 * list closes (axe aria-input-field-name). The combobox that opens it has a name and points at it with aria-controls, so the
 * listbox takes the combobox's name.
 */
export function nameListboxes(root: ParentNode): void {
  root.querySelectorAll<HTMLElement>('[role="listbox"][id]').forEach((box) => {
    if (box.hasAttribute('aria-label') || box.hasAttribute('aria-labelledby')) return;
    const owner = document.querySelector<HTMLElement>(`[role="combobox"][aria-controls="${CSS.escape(box.id)}"]`);
    const label = owner?.getAttribute('aria-label');
    const labelledBy = owner?.getAttribute('aria-labelledby');
    if (label) box.setAttribute('aria-label', label);
    else if (labelledBy) box.setAttribute('aria-labelledby', labelledBy);
  });
}

/** Names every listbox and part now, whenever the page adds one, and when the language changes. */
export function watchPartNames(root: HTMLElement = document.body): () => void {
  const name = () => {
    nameListboxes(root);
    nameParts(root, i18n.t);
  };
  name();
  const observer = new MutationObserver(name);
  observer.observe(root, { childList: true, subtree: true });
  i18n.on('languageChanged', name);
  return () => {
    observer.disconnect();
    i18n.off('languageChanged', name);
  };
}
