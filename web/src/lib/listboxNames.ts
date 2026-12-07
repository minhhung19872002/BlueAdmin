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

/** Names every listbox now and whenever the page adds one. */
export function watchListboxNames(root: HTMLElement = document.body): () => void {
  nameListboxes(root);
  const observer = new MutationObserver(() => nameListboxes(root));
  observer.observe(root, { childList: true, subtree: true });
  return () => observer.disconnect();
}
