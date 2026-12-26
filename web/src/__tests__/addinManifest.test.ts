import { describe, expect, it } from 'vitest';
import { readManifest } from '../lib/addinManifest';

describe('add-in manifest', () => {
  const file = JSON.stringify({ id: 'vn.example.hello', name: { en: 'Hello', vi: 'Xin chào' }, version: '1.0.0', permissions: ['document.read', 3], allowedOrigins: ['https://api.example.vn'] });
  it('reads the name in the language on screen and what the add-in may do', () => {
    expect(readManifest(file, 'vi')).toEqual({ id: 'vn.example.hello', name: 'Xin chào', version: '1.0.0', permissions: ['document.read'], allowedOrigins: ['https://api.example.vn'] });
    expect(readManifest(file, 'fr')?.name).toBe('Hello');
  });
  it('refuses what is not a manifest', () => {
    for (const text of ['', '<OfficeApp/>', '[]', 'null', '{"name":"x"}']) expect(readManifest(text, 'en')).toBeNull();
  });
});
