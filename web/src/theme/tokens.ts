// The only place with colour values (CLAUDE.md: no colours written elsewhere). Contrast checked for WCAG 2.1 AA on both themes.
export const palette = {
  light: {
    primary: '#0f5fbf',
    bg: '#f5f7fa',
    surface: '#ffffff',
    text: '#1b1f24',
    textMuted: '#4a5563',
    border: '#d6dbe2',
    success: '#1a7f37',
    warning: '#9a6700',
    danger: '#c62828',
    info: '#0f5fbf',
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
    bg: '#14171c',
    surface: '#1d2128',
    text: '#e7ebf0',
    textMuted: '#a9b3c0',
    border: '#343b46',
    success: '#4ac26b',
    warning: '#d4a72c',
    danger: '#f07178',
    info: '#5ea3f0',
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
