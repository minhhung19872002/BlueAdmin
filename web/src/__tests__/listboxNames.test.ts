import { describe, expect, it } from 'vitest';
import { nameListboxes } from '../lib/listboxNames';

describe('nameListboxes', () => {
  it('gives an unnamed listbox the name of the combobox that controls it', () => {
    document.body.innerHTML =
      '<input role="combobox" aria-label="Domain" aria-controls="r1_list"><div role="listbox" id="r1_list"></div>' +
      '<span id="lbl">Role</span><input role="combobox" aria-labelledby="lbl" aria-controls="r2_list"><div role="listbox" id="r2_list"></div>' +
      '<div role="listbox" id="named" aria-label="Kept"></div><input role="combobox" aria-label="Other" aria-controls="named">';
    nameListboxes(document.body);
    expect(document.getElementById('r1_list')?.getAttribute('aria-label')).toBe('Domain');
    expect(document.getElementById('r2_list')?.getAttribute('aria-labelledby')).toBe('lbl');
    expect(document.getElementById('named')?.getAttribute('aria-label')).toBe('Kept');
  });
});
