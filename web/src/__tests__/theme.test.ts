import { theme } from 'antd';
import { describe, expect, it } from 'vitest';
import { themeFor } from '../theme/theme';
import { palette, type Mode } from '../theme/tokens';

// WCAG 2.1 relative luminance and contrast ratio.
function luminance(hex: string): number {
  const [r, g, b] = [1, 3, 5].map((i) => {
    const v = parseInt(hex.slice(i, i + 2), 16) / 255;
    return v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(a: string, b: string): number {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

// Colours Ant Design paints text with (links, link/text/danger buttons, form errors), at rest, hovered and pressed.
const textTokens = [
  'colorPrimary', 'colorPrimaryHover', 'colorPrimaryActive', 'colorPrimaryText', 'colorPrimaryTextHover', 'colorPrimaryTextActive',
  'colorLink', 'colorLinkHover', 'colorLinkActive',
  'colorError', 'colorErrorHover', 'colorErrorActive', 'colorErrorText', 'colorErrorTextHover', 'colorErrorTextActive',
] as const;

// Solid fills carrying onPrimary text (primary and danger buttons), at rest, hovered and pressed.
const fillTokens = ['colorPrimary', 'colorPrimaryHover', 'colorPrimaryActive', 'colorError', 'colorErrorHover', 'colorErrorActive'] as const;

describe.each(['light', 'dark'] as Mode[])('%s theme, as Ant Design computes it', (mode) => {
  const config = themeFor(mode);
  const token = theme.getDesignToken({ ...config, algorithm: config.algorithm });
  const p = palette[mode];

  it.each(textTokens)('%s keeps 4.5:1 on surfaces and on the page background', (name) => {
    const value = token[name] as string;
    expect(Math.min(contrast(value, p.surface), contrast(value, p.bg)), `${name} ${value}`).toBeGreaterThanOrEqual(4.5);
  });

  it.each(fillTokens)('text on a %s fill keeps 4.5:1', (name) => {
    const value = token[name] as string;
    expect(contrast(p.onPrimary, value), `${name} ${value}`).toBeGreaterThanOrEqual(4.5);
  });

  // Tags, alerts and status text: on their own tint, on surfaces and on the page; the solid status colour as text or as a fill.
  it.each(['Success', 'Warning', 'Error', 'Info'] as const)('%s status colours keep 4.5:1', (status) => {
    const text = token[`color${status}Text`] as string;
    const tint = token[`color${status}Bg`] as string;
    const solid = token[`color${status}`] as string;
    expect(contrast(text, tint), `text on tint ${text}/${tint}`).toBeGreaterThanOrEqual(4.5);
    expect(Math.min(contrast(text, p.surface), contrast(text, p.bg)), `text ${text}`).toBeGreaterThanOrEqual(4.5);
    expect(Math.min(contrast(solid, p.surface), contrast(solid, p.bg)), `solid ${solid}`).toBeGreaterThanOrEqual(4.5);
    expect(contrast(p.onPrimary, solid), `text on solid ${solid}`).toBeGreaterThanOrEqual(4.5);
  });

  it.each(['colorTextSecondary', 'colorTextTertiary', 'colorTextDescription', 'colorTextPlaceholder', 'colorTextLabel'] as const)(
    '%s keeps 4.5:1',
    (name) => {
      const value = token[name] as string;
      expect(Math.min(contrast(value, p.surface), contrast(value, p.bg)), `${name} ${value}`).toBeGreaterThanOrEqual(4.5);
    },
  );
});
