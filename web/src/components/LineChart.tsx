import { useId, useMemo, useState } from 'react';
import { Empty, Grid } from 'antd';
import { useTranslation } from 'react-i18next';
import { formatNumber } from '../lib/format';
import { spread } from '../lib/spread';

export interface Series {
  key: string;
  label: string;
  values: (number | null)[];
}

const wide = { W: 720, H: 260, PAD: { top: 16, right: 96, bottom: 28, left: 48 } };
/** A phone draws at about its own width, so the text keeps its size; the legend names the lines instead of end labels. */
const narrow = { W: 340, H: 220, PAD: { top: 16, right: 12, bottom: 28, left: 40 } };

/** Line chart with fixed-order series colours, legend + direct end labels, crosshair tooltip (dataviz rules). Text uses text tokens. */
export function LineChart({ title, x, series, locale, formatX }: { title: string; x: string[]; series: Series[]; locale: string; formatX: (v: string) => string }) {
  const { t } = useTranslation();
  const id = useId();
  const isNarrow = Grid.useBreakpoint().sm === false;
  const { W, H, PAD } = isNarrow ? narrow : wide;
  const [hover, setHover] = useState<number | null>(null);
  const max = useMemo(() => Math.max(1, ...series.flatMap((s) => s.values.filter((v): v is number => v !== null))), [series]);
  const step = Math.pow(10, Math.floor(Math.log10(max)));
  const top = Math.ceil(max / step) * step;
  const px = (i: number) => PAD.left + (x.length <= 1 ? 0 : (i * (W - PAD.left - PAD.right)) / (x.length - 1));
  const py = (v: number) => PAD.top + (1 - v / top) * (H - PAD.top - PAD.bottom);
  const ticks = [0, top / 2, top];
  const path = (vals: (number | null)[]) =>
    vals.map((v, i) => (v === null ? null : `${i === 0 || vals[i - 1] === null ? 'M' : 'L'}${px(i).toFixed(1)},${py(v).toFixed(1)}`)).filter(Boolean).join(' ');
  const labelIdx = [0, Math.floor((x.length - 1) / 2), x.length - 1].filter((v, i, a) => a.indexOf(v) === i);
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
                {formatNumber(v, locale)}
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
                s.values[hover] === null ? null : <circle key={s.key} cx={px(hover)} cy={py(s.values[hover]!)} r={4} className={`ba-chart-dot ba-fill-${(i % 4) + 1}`} />,
              )}
            </g>
          )}
          <rect x={PAD.left} y={PAD.top} width={W - PAD.left - PAD.right} height={H - PAD.top - PAD.bottom} fill="transparent" onMouseMove={onMove} onMouseLeave={() => setHover(null)} />
        </svg>
        {hover !== null && (
          <div className="ba-chart-tip" role="status" style={{ insetInlineStart: `${(px(hover) / W) * 100}%` }}>
            <strong>{formatX(x[hover])}</strong>
            {series.map((s, i) => (
              <div key={s.key}>
                <span className={`ba-swatch ba-series-${(i % 4) + 1}`} aria-hidden="true" /> {s.label}: {s.values[hover] === null ? t('reports.noData') : formatNumber(s.values[hover]!, locale)}
              </div>
            ))}
          </div>
        )}
      </div>
    </figure>
  );
}
