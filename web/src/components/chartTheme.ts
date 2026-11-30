/** Colour-vision-validated categorical order, with separately stepped values per surface. */
export const SERIES = {
  light: ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2', '#ec4647'],
  dark: ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'],
};
export const MAX_SERIES = 8;

export const INK = {
  light: { primary: '#191919', secondary: '#666666', grid: '#e7e7e7', axis: '#c2c2c2', surface: '#ffffff' },
  dark: { primary: '#efefef', secondary: '#9c9c9c', grid: '#303030', axis: '#474747', surface: '#191919' },
};

export const STATUS = { good: '#0aac23', warning: '#fbb315', critical: '#dc3c3d', neutral: '#8c8c8c' };

export function baseOption(dark: boolean) {
  const ink = dark ? INK.dark : INK.light;
  return {
    color: dark ? SERIES.dark : SERIES.light,
    backgroundColor: 'transparent',
    textStyle: { fontFamily: 'system-ui, -apple-system, "Segoe UI", sans-serif', color: ink.secondary },
    grid: { left: 8, right: 16, top: 36, bottom: 8, containLabel: true },
    tooltip: {
      trigger: 'axis', confine: true, backgroundColor: ink.surface, borderColor: ink.grid,
      textStyle: { color: ink.primary }, axisPointer: { type: 'line', lineStyle: { color: ink.axis } },
    },
  };
}

export function axisStyle(dark: boolean) {
  const ink = dark ? INK.dark : INK.light;
  return {
    axisLine: { lineStyle: { color: ink.axis } },
    axisLabel: { color: ink.secondary, hideOverlap: true },
    splitLine: { lineStyle: { color: ink.grid } },
  };
}
