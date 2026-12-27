import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, expect, it } from 'vitest';
import { PartialNotice } from '../components/PartialNotice';
import i18n from '../i18n';
import { detailLabel, detailValue } from '../lib/auditDetails';

afterEach(async () => {
  cleanup();
  await i18n.changeLanguage('en');
});

it('says which services have more activity than was read, and nothing when all was read', () => {
  const { rerender } = render(<PartialNotice products={['BlueMail', 'BlueChat']} />);
  expect(screen.getByRole('status').textContent).toContain('There is more activity in BlueMail and BlueChat');
  rerender(<PartialNotice products={[]} />);
  expect(screen.queryByRole('status')).toBeNull();
});

it('names the details of an audit entry in words and keeps what has no name', async () => {
  expect(detailLabel(i18n.t, 'kind')).toBe('Kind');
  expect(detailLabel(i18n.t, 'somethingNew')).toBe('somethingNew');
  expect(detailValue(i18n.t, 'missing', 'MAIL DRIVE')).toBe('BlueMail, BlueDrive');
  expect(detailValue(i18n.t, 'service', 'NEW')).toBe('NEW');
  expect(detailValue(i18n.t, 'title', 'MAIL')).toBe('MAIL');
  await i18n.changeLanguage('vi');
  expect(detailLabel(i18n.t, 'concealed')).toBe('Đã ẩn tên');
  expect(detailValue(i18n.t, 'concealed', 'true')).toBe('Có');
});
