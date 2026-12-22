import { describe, expect, it } from 'vitest';
import { can, canInUnits, canOnUser, type Me } from '../api/me';

const me = (permissions: string[], units: Me['units']) => ({ permissions, units }) as unknown as Me;

/** Roles over some organizational units (docs/11 M-146). */
describe('unit-scoped permissions', () => {
  const helper = me([], [
    { name: 'Sales', unitIds: ['s', 's1'], permissions: ['UsersRead', 'UsersWrite'] },
    { name: 'Support', unitIds: ['p'], permissions: ['UsersRead', 'UsersResetPassword'] },
  ]);

  it('never counts as tenant-wide', () => {
    expect(can(helper, 'UsersRead')).toBe(false);
    expect(canInUnits(helper, 'UsersRead')).toBe(true);
    expect(canInUnits(helper, 'UsersDelete')).toBe(false);
  });

  it('holds only in the unit the role is for, and those below', () => {
    expect(canOnUser(helper, 'UsersWrite', { orgUnitId: 's1' })).toBe(true);
    expect(canOnUser(helper, 'UsersWrite', { orgUnitId: 'p' })).toBe(false);
    expect(canOnUser(helper, 'UsersResetPassword', { orgUnitId: 'p' })).toBe(true);
    expect(canOnUser(helper, 'UsersRead', { orgUnitId: null })).toBe(false);
  });

  it('leaves tenant-wide permissions as they are', () => {
    const admin = me(['UsersWrite'], null);
    expect(canOnUser(admin, 'UsersWrite', { orgUnitId: null })).toBe(true);
    expect(canInUnits(admin, 'UsersRead')).toBe(false);
  });
});
