import { describe, expect, it } from 'vitest';
import { fromBase64Url, toBase64Url } from '../lib/push';

describe('push keys', () => {
  it('converts between base64url without padding and bytes', () => {
    const bytes = Uint8Array.from([4, 251, 255, 191, 0, 62, 63]);
    const text = toBase64Url(bytes.buffer);
    expect(text).toBe('BPv_vwA-Pw');
    expect([...fromBase64Url(text)]).toEqual([...bytes]);
    expect(toBase64Url(null)).toBe('');
  });
});
