import { theme as antTheme, type ThemeConfig } from 'antd';
import { palette, type Mode } from './tokens';

export function themeFor(mode: Mode): ThemeConfig {
  const p = palette[mode];
  return {
    algorithm: mode === 'dark' ? antTheme.darkAlgorithm : antTheme.defaultAlgorithm,
    token: {
      colorPrimary: p.primary,
      colorBgLayout: p.bg,
      colorBgContainer: p.surface,
      colorText: p.text,
      colorTextSecondary: p.textMuted,
      colorBorder: p.border,
      colorSuccess: p.success,
      colorWarning: p.warning,
      colorError: p.danger,
      colorInfo: p.info,
      borderRadius: 6,
      fontFamily: "'Segoe UI', system-ui, -apple-system, 'Noto Sans', sans-serif",
    },
    components: {
      Layout: { headerBg: p.topBar, headerColor: p.topBarText, siderBg: p.surface, bodyBg: p.bg },
    },
  };
}

/** CSS variables for the few places styled outside Ant Design components. */
export function cssVars(mode: Mode): Record<string, string> {
  const p = palette[mode];
  return Object.fromEntries(Object.entries(p).map(([k, v]) => [`--ba-${k}`, v]));
}
