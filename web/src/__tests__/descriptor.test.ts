import { describe, expect, it } from 'vitest';
import { checkField, toWire, type FieldDescriptor } from '../components/DescriptorForm';

const field = (over: Partial<FieldDescriptor>): FieldDescriptor => ({ key: 'k', type: 'string', value: null, editable: true, ...over });

describe('field descriptors (admin contract 3.3)', () => {
  it('checks required, ranges, length and patterns', () => {
    expect(checkField(field({ required: true }), '')).toBe('field_required');
    expect(checkField(field({}), '')).toBeNull();
    expect(checkField(field({ type: 'int', constraints: { min: 1, max: 10 } }), 11)).toBe('field_invalid');
    expect(checkField(field({ type: 'int', constraints: { min: 1, max: 10 } }), 5)).toBeNull();
    expect(checkField(field({ constraints: { maxLength: 3 } }), 'abcd')).toBe('field_invalid');
    expect(checkField(field({ constraints: { pattern: '[a-z]+' } }), 'ab1')).toBe('field_invalid');
    expect(checkField(field({ type: 'email' }), 'not-an-email')).toBe('field_invalid');
    expect(checkField(field({ type: 'url' }), 'http://x.test')).toBe('field_invalid');
    expect(checkField(field({ type: 'emails', constraints: { maxItems: 1 } }), ['a@x.test', 'b@x.test'])).toBe('field_invalid');
  });

  it('leaves a pattern the browser cannot read to the product', () => {
    expect(checkField(field({ constraints: { pattern: '(?i)[a-z' } }), 'abc')).toBeNull();
  });

  it('takes a limit the product wrote as null for no limit', () => {
    // BlueChat and BlueDrive write every member of the constraints, the unset ones as null.
    const none = { min: null, max: null, maxLength: null, minLength: null, pattern: null, options: null, maxItems: null };
    expect(checkField(field({ type: 'bytes', constraints: { ...none, min: 0 } }), 5 * 1024 ** 3)).toBeNull();
    expect(checkField(field({ type: 'int', constraints: { ...none, max: 10 } }), -1)).toBeNull();
    expect(checkField(field({ constraints: none }), 'Acme')).toBeNull();
    expect(checkField(field({ type: 'emails', constraints: none }), ['a@x.test'])).toBeNull();
    expect(checkField(field({ type: 'bytes', constraints: { ...none, min: 0 } }), -1)).toBe('field_invalid');
  });

  it('sends only ids for user fields', () => {
    expect(toWire({ one: { id: 'u1', displayName: 'A' }, many: [{ id: 'u1' }, { id: 'u2' }], n: 3, s: 'x', none: null })).toEqual({
      one: 'u1',
      many: ['u1', 'u2'],
      n: 3,
      s: 'x',
      none: null,
    });
  });
});
