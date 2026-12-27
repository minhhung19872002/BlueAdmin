/**
 * Tab in an open multiple Select: antd treats it as Enter, so it takes the highlighted choice out again and keeps the
 * focus. Here Tab only moves on, as in every other field; the list closes when the field loses the focus.
 */
export function letTabLeaveMultiSelects(target: Window = window): () => void {
  const onKeyDown = (e: KeyboardEvent) => {
    if (e.key === 'Tab' && e.target instanceof Element && e.target.closest('.ant-select-multiple')) e.stopPropagation();
  };
  target.addEventListener('keydown', onKeyDown, true);
  return () => target.removeEventListener('keydown', onKeyDown, true);
}
