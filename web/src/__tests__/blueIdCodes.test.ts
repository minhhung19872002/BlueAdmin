import { errorText } from '../components/Gated';
import i18n from '../i18n';
import en from '../i18n/en.json';
import vi from '../i18n/vi.json';
import { reasonText } from '../lib/reasonText';
import { signInFailure } from '../lib/signInFailure';
import { cell } from '../modules/reports/ReportsPage';
import type { Me } from '../api/me';

/** Codes BlueID answers to the calls BlueAdmin makes (contract 12), as its API sends them. */
const errorCodes = [
  'partner_not_found', 'partner_is_self', 'consent_request_decided', 'saml_entity_taken', 'assignment_exists', 'cannot_act_on_self', 'cannot_disable_self',
  'usage_location_invalid', 'address_invalid', 'upn_invalid', 'manager_cycle', 'manager_not_found', 'org_unit_too_deep', 'role_already_assigned', 'role_not_assigned',
  'admin_role_unknown', 'admin_role_tenant_only', 'group_rule_invalid', 'group_mail_required', 'group_managed_elsewhere', 'group_nesting_cycle', 'owner_exists',
  'member_not_found', 'guest_already_invited', 'guest_invitations_disabled', 'guest_domain_not_allowed', 'cross_tenant_blocked', 'password_common', 'password_reused',
  'password_too_few_classes', 'federated_domain_password', 'policy_value_out_of_range', 'saml_app_invalid', 'saml_metadata_invalid', 'outbound_token_required',
  'consent_not_found', 'consent_request_reason_invalid', 'catalog_review_decided', 'branding_color_invalid', 'support_session_read_only', 'user_still_provisioned',
  'tenant_suspended', 'rate_limited', 'conflict', 'insufficient_scope', 'internal_error', 'target_is_administrator', 'license_seats_exhausted',
  'subscription_not_active', 'subscription_not_found',
];
/** What BlueID writes in its sign-in log. */
const failureCodes = [
  'unknown_user', 'locked', 'bad_password', 'bad_current_password', 'pass_through_unavailable', 'federated_domain', 'resource_account', 'user_disabled', 'tenant_inactive',
  'stamp_changed', 'blocked_by_policy', 'app_blocked', 'guest_pending', 'guest_expired', 'home_account_inactive', 'cross_tenant_blocked', 'phr_required', 'mfa_failed',
  'mfa_locked', 'mfa_code_invalid', 'mfa_code_reused', 'mfa_required', 'mfa_enrolment_required', 'extra_challenge', 'partner_access_ended', 'mfa_code_expired',
];

it.each(['en', 'vi'] as const)('says in words what BlueID answered (%s)', (lang) => {
  const t = i18n.getFixedT(lang);
  expect(errorCodes.filter((code) => errorText(t, { code }) === t('error.generic', { code }))).toEqual([]);
  expect(failureCodes.filter((code) => signInFailure(t, code) === code)).toEqual([]);
});

it('has the same texts in both languages', () => {
  expect(Object.keys(vi.error).sort()).toEqual(Object.keys(en.error).sort());
  expect(Object.keys(vi.signInFailure).sort()).toEqual(Object.keys(en.signInFailure).sort());
});

it('keeps the technical ending, and leaves an unknown code as it came', () => {
  const t = i18n.getFixedT('en');
  expect(signInFailure(t, 'reset_mfa_locked')).toBe('Password reset: Second step locked after too many wrong codes');
  expect(signInFailure(t, 'passkey_origin_mismatch')).toBe('The passkey was not accepted (passkey_origin_mismatch)');
  expect(signInFailure(t, 'saml_audience')).toContain('(saml_audience)');
  expect(signInFailure(t, 'federated_user_not_found')).toContain('(federated_user_not_found)');
  expect(signInFailure(t, 'something_new')).toBe('something_new');
  expect(signInFailure(t, null)).toBe('');
});

it('uses these words in the sign-in report', () => {
  const column = { key: 'failureCode', type: 'string', labelKey: 'reports.identity.col.failureCode' } as Parameters<typeof cell>[0];
  expect(cell(column, 'bad_password', { locale: 'en', timeZone: 'UTC' } as Me, i18n.getFixedT('en'))).toBe('Wrong password');
});

it('says that an imported person exists although a field was not saved', () => {
  const t = i18n.getFixedT('en');
  expect(reasonText(t, 'profile_failed usage_location_invalid')).toContain('two-letter country code');
});
