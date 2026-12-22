/** Connectivity test of the browser to BlueAdmin (docs/11 M-294): what the measured numbers mean. */
export type Grade = 'good' | 'fair' | 'poor';

/** Middle value: one slow answer does not decide the result. */
export function median(values: number[]): number {
  const s = [...values].sort((a, b) => a - b);
  const m = Math.floor(s.length / 2);
  return s.length === 0 ? 0 : s.length % 2 ? s[m] : (s[m - 1] + s[m]) / 2;
}

/** Average change between one answer and the next. */
export function jitter(values: number[]): number {
  if (values.length < 2) return 0;
  return values.slice(1).reduce((sum, v, i) => sum + Math.abs(v - values[i]), 0) / (values.length - 1);
}

export function mbps(bytes: number, ms: number): number {
  return ms <= 0 ? 0 : (bytes * 8) / 1000 / ms;
}

const low = (good: number, fair: number) => (v: number): Grade => (v <= good ? 'good' : v <= fair ? 'fair' : 'poor');
const high = (good: number, fair: number) => (v: number): Grade => (v >= good ? 'good' : v >= fair ? 'fair' : 'poor');

export const grade = {
  response: low(150, 300),
  jitter: low(30, 60),
  failed: low(0, 10),
  download: high(10, 2),
  upload: high(5, 1),
};
export type Metric = keyof typeof grade;
