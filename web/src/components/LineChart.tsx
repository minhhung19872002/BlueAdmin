import { useId, useMemo, useState } from 'react';
import { Empty, Grid } from 'antd';
import { useTranslation } from 'react-i18next';
import { formatBytes, formatNumber } from '../lib/format';
import { spread } from '../lib/spread';

export interface Series {
  key: string;
  label: string;
  values: (number | null)[];
}

const wide = { W: 720, H: 260, PAD: { top: 16, right: 96, bottom: 28, left: 48 } };
/** A phone draws at about its own width, so the text keeps its size; the legend names the lines instead of end labels. */
const narrow = { W: 340, H: 220, PAD: { top: 16, right: 12, bottom: 28, left: 40 } };

/** Line chart with fixed-order series colours, legend + direct end labels, crosshair tooltip (dataviz rules). Text uses text tokens. All lines share one unit. */
export function LineChart({ title, x, series, locale, formatX, unit }: { title: string; x: string[]; series: Series[]; locale: string; formatX: (v: string) => string; unit?: 'bytes' | 'percent' }) {
  const { t } = useTranslation();
  const id = useId();
  const isNarrow = Grid.useBreakpoint().sm === false;
  const { W, H, PAD: pad } = isNarrow ? narrow : wide;
  const [pointed, setHover] = useState<number | null>(null);
  // Another period can have fewer days than the one that was pointed at.
  const hover = pointed !== null && pointed < x.length ? pointed : null;
  const text = (v: number) => (unit === 'bytes' ? formatBytes(v, locale) : unit === 'percent' ? `${formatNumber(v, locale)}%` : formatNumber(v, locale));
  const max = useMemo(() => Math.max(1, ...series.flatMap((s) => s.values.filter((v): v is number => v !== null))), [series]);
  // Bytes get round values in the unit they are shown in.
  const scale = unit === 'bytes' ? Math.pow(1024, Math.min(4, Math.floor(Math.log2(max) / 10))) : 1;
  const step = Math.pow(10, Math.floor(Math.log10(max / scale)));
  const steps = Math.ceil(max / scale / step);
  // Half of the top is a line too: people and messages come in whole numbers.
  const top = (step === 1 && !unit && steps % 2 === 1 ? steps + 1 : steps) * step * scale;
  // Room for the words beside the lines, at about 7 units a character.
  const axisRoom = Math.max(...[top / 2, top].map((v) => text(v).length)) * 7 + 12;
  const labelRoom = isNarrow || series.length > 4 ? 0 : Math.max(0, ...series.map((s) => s.label.length)) * 7 + 12;
  const PAD = { ...pad, left: Math.max(pad.left, axisRoom), right: Math.max(pad.right, Math.min(labelRoom, 240)) };
  const px = (i: number) => PAD.left + (x.length <= 1 ? 0 : (i * (W - PAD.left - PAD.right)) / (x.length - 1));
  const py = (v: number) => PAD.top + (1 - v / top) * (H - PAD.top - PAD.bottom);
  const ticks = [0, top / 2, top];
  const path = (vals: (number | null)[]) =>
    vals.map((v, i) => (v === null ? null : `${i === 0 || vals[i - 1] === null ? 'M' : 'L'}${px(i).toFixed(1)},${py(v).toFixed(1)}`)).filter(Boolean).join(' ');
  const thirds = [0, Math.floor((x.length - 1) / 2), x.length - 1].filter((v, i, a) => a.indexOf(v) === i);
  // The date in the middle is left out where the three do not fit side by side, at the same width a character.
  const thirdsRoom = thirds.reduce((sum, i) => sum + formatX(x[i]).length * 7 + 8, 0);
  const labelIdx = thirdsRoom > W - PAD.left - PAD.right ? thirds.filter((i) => i === 0 || i === x.length - 1) : thirds;
  // End labels of lines that finish close together are moved apart, in the order of the lines.
  const ends = series
    .map((s, i) => ({ i, last: s.values.map((v, j) => (v === null ? -1 : j)).reduce((a, b) => Math.max(a, b), -1) }))
    .filter((e) => e.last >= 0)
    .map((e) => ({ ...e, y: py(series[e.i].values[e.last]!) }));
  const labelYs = spread(ends.map((e) => e.y), 16, PAD.top, H - PAD.bottom);
  const onMove = (e: React.MouseEvent<SVGRectElement>) => {
    const box = e.currentTarget.getBoundingClientRect();
    const rel = ((e.clientX - box.left) / box.width) * (W - PAD.left - PAD.right);
    setHover(Math.max(0, Math.min(x.length - 1, Math.round((rel / (W - PAD.left - PAD.right)) * (x.length - 1)))));
  };
  if (!series.some((s) => s.values.some((v) => v !== null))) return <Empty description={`${title}: ${t('reports.noData')}`} />;
  return (
    <figure className="ba-chart" aria-labelledby={`${id}-t`}>
      <figcaption id={`${id}-t`} className="ba-chart-title">
        {title}
      </figcaption>
      {series.length > 1 && (
        <ul className="ba-chart-legend">
          {series.map((s, i) => (
            <li key={s.key}>
              <span className={`ba-swatch ba-series-${(i % 4) + 1}`} aria-hidden="true" />
              {s.label}
            </li>
          ))}
        </ul>
      )}
      <div className="ba-chart-box">
        <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={title} className="ba-chart-svg">
          {ticks.map((v) => (
            <g key={v}>
              <line x1={PAD.left} x2={W - PAD.right} y1={py(v)} y2={py(v)} className="ba-chart-grid" />
              <text x={PAD.left - 6} y={py(v)} className="ba-chart-axis" textAnchor="end" dominantBaseline="middle">
                {text(v)}
              </text>
            </g>
          ))}
          {labelIdx.map((i) => (
            <text key={i} x={px(i)} y={H - 8} className="ba-chart-axis" textAnchor={i === 0 ? 'start' : i === x.length - 1 ? 'end' : 'middle'}>
              {formatX(x[i])}
            </text>
          ))}
          {series.map((s, i) => {
            const end = ends.findIndex((e) => e.i === i);
            return (
              <g key={s.key}>
                <path d={path(s.values)} className={`ba-chart-line ba-stroke-${(i % 4) + 1}`} />
                {/* A day without a day next to it has no line to be on. */}
                {s.values.map((v, j) =>
                  v !== null && (s.values[j - 1] ?? null) === null && (s.values[j + 1] ?? null) === null ? <circle key={j} cx={px(j)} cy={py(v)} r={4} className={`ba-chart-dot ba-fill-${(i % 4) + 1}`} /> : null,
                )}
                {end >= 0 && series.length <= 4 && !isNarrow && (
                  <text x={px(ends[end].last) + 6} y={labelYs[end]} className="ba-chart-label" dominantBaseline="middle">
                    {s.label}
                  </text>
                )}
              </g>
            );
          })}
          {hover !== null && (
            <g>
              <line x1={px(hover)} x2={px(hover)} y1={PAD.top} y2={H - PAD.bottom} className="ba-chart-cross" />
              {series.map((s, i) =>
                (s.values[hover] ?? null) === null ? null : <circle key={s.key} cx={px(hover)} cy={py(s.values[hover]!)} r={4} className={`ba-chart-dot ba-fill-${(i % 4) + 1}`} />,
              )}
            </g>
          )}
          <rect x={PAD.left} y={PAD.top} width={W - PAD.left - PAD.right} height={H - PAD.top - PAD.bottom} fill="transparent" onMouseMove={onMove} onMouseLeave={() => setHover(null)} />
        </svg>
        {hover !== null && (
          <div className="ba-chart-tip" role="status" style={{ insetInlineStart: `${(px(hover) / W) * 100}%`, transform: `translateX(-${(px(hover) / W) * 100}%)` }}>
            <strong>{formatX(x[hover])}</strong>
            {series.map((s, i) => (
              <div key={s.key}>
                <span className={`ba-swatch ba-series-${(i % 4) + 1}`} aria-hidden="true" /> {s.label}: {(s.values[hover] ?? null) === null ? t('reports.noData') : text(s.values[hover]!)}
              </div>
            ))}
          </div>
        )}
      </div>
    </figure>
  );
}
