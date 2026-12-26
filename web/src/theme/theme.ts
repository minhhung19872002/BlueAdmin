import { theme as antTheme, type ThemeConfig } from 'antd';
import { palette, type Mode } from './tokens';

/** People who ask for less motion: Ant Design's own motion off too, else popups wait for an animation the CSS has removed. */
const reducedMotion = typeof window !== 'undefined' && !!window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;

export function themeFor(mode: Mode): ThemeConfig {
  const p = palette[mode];
  return {
    algorithm: mode === 'dark' ? antTheme.darkAlgorithm : antTheme.defaultAlgorithm,
    token: {
      motion: !reducedMotion,
      colorPrimary: p.primary,
      colorTextLightSolid: p.onPrimary,
      colorBgLayout: p.bg,
      colorBgContainer: p.surface,
      colorText: p.text,
      colorTextSecondary: p.textMuted,
      // Secondary/description text keeps 4.5:1 (WCAG 2.1 AA); the Ant Design defaults are lighter.
      colorTextDescription: p.textMuted,
      colorTextTertiary: p.textMuted,
      colorTextPlaceholder: p.textMuted,
      colorBorder: p.border,
      colorSuccess: p.success,
      colorWarning: p.warning,
      colorError: p.danger,
      colorInfo: p.info,
      colorSuccessBg: p.successBg,
      colorWarningBg: p.warningBg,
      colorErrorBg: p.dangerBg,
      colorInfoBg: p.infoBg,
      colorSuccessText: p.success,
      colorWarningText: p.warning,
      colorErrorText: p.danger,
      colorInfoText: p.info,
      // Hover/pressed text and fills keep 4.5:1 too (theme.test.ts checks the tokens Ant Design ends up with).
      colorPrimaryHover: p.primaryHover,
      colorPrimaryActive: p.primaryActive,
      colorPrimaryTextHover: p.primaryHover,
      colorPrimaryTextActive: p.primaryActive,
      colorLinkHover: p.primaryHover,
      colorLinkActive: p.primaryActive,
      colorErrorHover: p.dangerHover,
      colorErrorActive: p.dangerActive,
      colorErrorTextHover: p.dangerHover,
      colorErrorTextActive: p.dangerActive,
      borderRadius: 6,
      fontFamily: "'Segoe UI', system-ui, -apple-system, 'Noto Sans', sans-serif",
    },
    components: {
      Layout: { headerBg: p.topBar, headerColor: p.topBarText, siderBg: p.surface, bodyBg: p.bg, headerHeight: 48 },
      Menu: { itemSelectedBg: p.navSelectedBg, itemSelectedColor: p.navSelectedText, subMenuItemSelectedColor: p.navSelectedText },
      Table: { rowSelectedBg: p.navSelectedBg, rowSelectedHoverBg: p.navSelectedBg },
    },
  };
}

/** CSS variables for the few places styled outside Ant Design components. */
export function cssVars(mode: Mode): Record<string, string> {
  const p = palette[mode];
  return Object.fromEntries(Object.entries(p).map(([k, v]) => [`--ba-${k}`, v]));
}
