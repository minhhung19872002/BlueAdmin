// The only place with colour values (CLAUDE.md: no colours written elsewhere). Contrast checked for WCAG 2.1 AA on both themes.
export const palette = {
  light: {
    primary: '#0f5fbf',
    // Text on solid primary/danger fills (buttons, badges): >= 4.5:1 on them and on their hover shades.
    onPrimary: '#ffffff',
    bg: '#f5f7fa',
    surface: '#ffffff',
    text: '#1b1f24',
    textMuted: '#4a5563',
    border: '#d6dbe2',
    success: '#116329',
    warning: '#7d4e00',
    danger: '#b3261e',
    info: '#0f5fbf',
    // Hover/pressed shades of links, buttons and danger actions (Ant Design's derived ones fall below 4.5:1).
    primaryHover: '#0b4fa0',
    primaryActive: '#054299',
    dangerHover: '#9c1f18',
    dangerActive: '#8c1311',
    // Tinted backgrounds of status tags/alerts; status text on them keeps >= 4.5:1.
    successBg: '#e6f4ea',
    warningBg: '#fff4d6',
    dangerBg: '#fdecec',
    infoBg: '#e7f0fb',
    // Selected navigation item (text on its background >= 4.5:1).
    navSelectedBg: '#e7f0fb',
    navSelectedText: '#0b4fa0',
    topBar: '#0b3d7a',
    topBarText: '#ffffff',
    // Chart series, fixed order (validated with the dataviz palette checks; light needs direct labels + table view).
    series1: '#257de0',
    series2: '#f47230',
    series3: '#00b894',
    series4: '#f2a600',
  },
  dark: {
    primary: '#5ea3f0',
    // Dark text: Ant Design's dark fills are light blues and reds, on which white falls below 4.5:1.
    onPrimary: '#0b1f3a',
    bg: '#14171c',
    surface: '#1d2128',
    text: '#e7ebf0',
    textMuted: '#a9b3c0',
    border: '#343b46',
    success: '#4ac26b',
    warning: '#d4a72c',
    // Seed: the dark algorithm darkens it (to #d1757a, 5.0:1 on surface); #f07178 became 4.3:1.
    danger: '#f2868c',
    info: '#5ea3f0',
    primaryHover: '#86b9f3',
    primaryActive: '#a3caf6',
    dangerHover: '#f4979c',
    dangerActive: '#f7b0b3',
    successBg: '#12261a',
    warningBg: '#2b2210',
    dangerBg: '#2d1517',
    infoBg: '#13233a',
    navSelectedBg: '#1f3550',
    navSelectedText: '#e7ebf0',
    topBar: '#0b1f3a',
    topBarText: '#ffffff',
    series1: '#338ced',
    series2: '#e76624',
    series3: '#00a888',
    series4: '#d28e05',
  },
} as const;

export type Mode = keyof typeof palette;
export type Palette = (typeof palette)[Mode];
