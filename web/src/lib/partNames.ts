import type { TFunction } from 'i18next';

/** Names some parts of Ant Design give themselves in English only, without a setting for them. */
const fixed: Record<string, string> = {
  'Increase Value': 'parts.increase',
  'Decrease Value': 'parts.decrease',
  'segmented control': 'parts.choices',
  'expanded dropdown': 'parts.moreTabs',
};

/** Icons that are all there is in a button of Ant Design: the search of a field (and its wait), the tabs that do not fit. */
const lone: Record<string, string> = { search: 'parts.search', loading: 'parts.loading', ellipsis: 'parts.moreTabs' };

/**
 * What screen readers say of Ant Design's own parts, in the language on screen. An icon calls itself by its file name ("user-add"): beside
 * a text it is decoration and says nothing; the icon that is all a button has names the button.
 */
export function nameParts(root: ParentNode, t: TFunction): void {
  root.querySelectorAll<HTMLElement>(Object.keys(fixed).map((n) => `[aria-label="${n}"]`).join(',')).forEach((el) => {
    el.dataset.part = fixed[el.getAttribute('aria-label')!];
  });
  root.querySelectorAll<HTMLElement>('.anticon[role="img"][aria-label]').forEach((icon) => {
    const name = icon.getAttribute('aria-label')!;
    if (!icon.classList.contains(`anticon-${name}`)) return; // named by the page
    const button = icon.closest<HTMLElement>('button, a, [role="button"]');
    const alone = button && !button.hasAttribute('aria-label') && !button.hasAttribute('aria-labelledby') && !button.textContent?.trim();
    if (!alone && !icon.hasAttribute('tabindex')) {
      icon.removeAttribute('role');
      icon.removeAttribute('aria-label');
      icon.setAttribute('aria-hidden', 'true');
    } else if (alone && lone[name]) icon.dataset.part = lone[name];
  });
  // The stars of a rating are icons only: each one says how many it stands for.
  root.querySelectorAll<HTMLElement>('.ant-rate [role="radio"][aria-posinset]').forEach((star) => {
    const name = t('parts.stars', { count: Number(star.getAttribute('aria-posinset')), total: star.getAttribute('aria-setsize') });
    if (star.getAttribute('aria-label') !== name) star.setAttribute('aria-label', name);
  });
  root.querySelectorAll<HTMLElement>('[data-part]').forEach((el) => {
    const name = t(el.dataset.part!);
    if (el.getAttribute('aria-label') !== name) el.setAttribute('aria-label', name);
  });
}
