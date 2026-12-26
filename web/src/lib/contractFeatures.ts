import type { FieldDescriptor } from '../components/DescriptorForm';

/**
 * Parts of the admin contract that a product may not have yet (docs/05-hop-dong-quan-tri.md 3.6): known by the keys, reports and columns it
 * answers with. What is missing is named on the page; once the product answers with it, it shows by itself and the name goes away.
 */
type Key = { feature: string; key: string };

const personMail: Key[] = [
  { feature: 'mailboxAccess', key: 'fullAccess' },
  { feature: 'webAccess', key: 'webAccess' },
  { feature: 'addressList', key: 'showInAddressList' },
];
const sharedMail: Key[] = [
  { feature: 'mailboxAccess', key: 'fullAccess' },
  { feature: 'autoReply', key: 'autoReplyEnabled' },
  { feature: 'sentItems', key: 'saveSentAs' },
];
const settings: Record<string, Key[]> = { MAIL: [{ feature: 'calendarSharing', key: 'calendarExternalSharing' }] };

const absent = (wanted: Key[], fields: Pick<FieldDescriptor, 'key'>[] | undefined) => {
  const has = new Set((fields ?? []).map((f) => f.key));
  // A document without any field (no mailbox yet) says nothing about what the product can do.
  return has.size === 0 ? [] : wanted.filter((w) => !has.has(w.key)).map((w) => w.feature);
};

export const missingOnCard = (product: string, resource: boolean, fields: Pick<FieldDescriptor, 'key'>[] | undefined): string[] =>
  product === 'MAIL' ? absent(resource ? sharedMail : personMail, fields) : [];

export const missingInSettings = (product: string, fields: Pick<FieldDescriptor, 'key'>[] | undefined): string[] => absent(settings[product] ?? [], fields);

export function missingReports(product: string, reports: { name: string; columns: { key: string }[] }[]): string[] {
  if (product === 'MAIL') return reports.some((r) => r.name === 'emailApps') ? [] : ['emailApps'];
  const active = product === 'OFFICE' ? reports.find((r) => r.name === 'activeUsers') : undefined;
  return active && !active.columns.some((c) => c.key.startsWith('activeUsers') && c.key !== 'activeUsers') ? ['platforms'] : [];
}
