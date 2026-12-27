import { useEffect, useRef, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import type { CategoryResult, RiskMonth, ScorePoint, SeverityCount } from '../api/types';
import { useText } from '../i18n';
import { Icon } from '../ui';

/** A chart with its numbers in a table behind a button: the table is the same information for everyone. */
export function ChartCard({ title, hint, head, rows, children, className = '' }: { title: string; hint?: string; head: string[]; rows: (string | number)[][]; children: ReactNode; className?: string }) {
  const { t } = useText();
  const [table, setTable] = useState(false);
  return (
    <section className={`card ${className}`}>
      <header className="card-header">
        <div>
          <h2>{title}</h2>
          {hint && <p className="hint">{hint}</p>}
        </div>
        {rows.length > 0 && (
          <button type="button" className="button small" aria-pressed={table} onClick={() => { setTable(!table); }}>
            {t('chart.table')}
          </button>
        )}
      </header>
      {rows.length === 0 ? (
        <p className="nothing">{t('chart.empty')}</p>
      ) : table ? (
        <div className="table-frame plain">
          <table aria-label={title}>
            <thead>
              <tr>
                {head.map((h, i) => (
                  <th key={h} scope="col" className={i > 0 ? 'right' : undefined}>
                    {h}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((row, r) => (
                <tr key={r}>
                  {row.map((cell, i) =>
                    i === 0 ? (
                      <th key={head[i]} scope="row">
                        {cell}
                      </th>
                    ) : (
                      <td key={head[i]} className="right">
                        {cell}
                      </td>
                    ),
                  )}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      ) : (
        children
      )}
    </section>
  );
}

function useWidth() {
  const frame = useRef<HTMLDivElement>(null);
  const [width, setWidth] = useState(560);
  useEffect(() => {
    const element = frame.current;
    if (!element) return;
    const observer = new ResizeObserver(([entry]) => {
      if (entry) setWidth(Math.max(240, Math.round(entry.contentRect.width)));
    });
    observer.observe(element);
    return () => {
      observer.disconnect();
    };
  }, []);
  return { frame, width };
}

function Tooltip({ x, y, width, children }: { x: number; y: number; width: number; children: ReactNode }) {
  // Near the right edge the box opens to the left, so that it is never cut.
  const left = x > width - 180;
  return (
    <div className={left ? 'tooltip left' : 'tooltip'} style={{ left: x, top: y }} role="presentation">
      {children}
    </div>
  );
}

export function Legend({ items }: { items: { color: string; label: string }[] }) {
  return (
    <ul className="legend">
      {items.map((item) => (
        <li key={item.color}>
          <span className={`swatch ${item.color}`} /> {item.label}
        </li>
      ))}
    </ul>
  );
}

const Height = 210;
const Left = 34;
const Right = 14;
const Top = 14;
const Bottom = 26;

/** Results of the completed assessments over time. */
export function ScoreChart({ points, onOpen }: { points: ScorePoint[]; onOpen: (point: ScorePoint) => void }) {
  const { t, date, percent, number } = useText();
  const { frame, width } = useWidth();
  const [active, setActive] = useState<number | null>(null);
  const times = points.map((p) => Date.parse(p.completedAt));
  const start = Math.min(...times);
  const span = Math.max(...times) - start;
  const x = (i: number) => (span === 0 ? (Left + width - Right) / 2 : Left + 8 + (((times[i] ?? start) - start) / span) * (width - Left - Right - 16));
  const y = (score: number) => Top + (1 - score / 100) * (Height - Top - Bottom);
  const chosen = active === null ? undefined : points[active];
  const last = points.length - 1;
  // Dates are written only where they have room.
  const labelled = points.map((_, i) => i).filter((i) => i === 0 || i === last || (x(i) - x(0) > 90 && x(last) - x(i) > 90 && points.length < 6));
  return (
    <div className="chart" ref={frame} onPointerLeave={() => { setActive(null); }}>
      <svg
        width={width}
        height={Height}
        role="group"
        aria-label={t('chart.scores')}
        onPointerMove={(event) => {
          const at = event.clientX - event.currentTarget.getBoundingClientRect().left;
          const nearest = points.reduce((best, _, i) => (Math.abs(x(i) - at) < Math.abs(x(best) - at) ? i : best), 0);
          setActive(nearest);
        }}
      >
        {[0, 25, 50, 75, 100].map((v) => (
          <g key={v}>
            <line className={v === 0 ? 'axis' : 'grid'} x1={Left} x2={width - Right} y1={y(v)} y2={y(v)} />
            <text className="tick" x={Left - 6} y={y(v) + 4} textAnchor="end">
              {number(v)}
            </text>
          </g>
        ))}
        {labelled.map((i) => (
          <text key={i} className="tick" x={x(i)} y={Height - 6} textAnchor={points.length === 1 ? 'middle' : i === 0 ? 'start' : i === last ? 'end' : 'middle'}>
            {date(points[i]?.completedAt)}
          </text>
        ))}
        {active !== null && <line className="crosshair" x1={x(active)} x2={x(active)} y1={Top} y2={Height - Bottom} />}
        <polyline className="line series-1" points={points.map((p, i) => `${x(i)},${y(p.score)}`).join(' ')} />
        {points.map((p, i) => (
          <circle
            key={p.assessmentId}
            className="marker series-1"
            cx={x(i)}
            cy={y(p.score)}
            r={active === i ? 6 : 4.5}
            tabIndex={0}
            role="link"
            aria-label={`${p.title}, ${date(p.completedAt)}: ${percent(p.score)}`}
            onFocus={() => { setActive(i); }}
            onBlur={() => { setActive(null); }}
            onClick={() => { onOpen(p); }}
            onKeyDown={(event) => { if (event.key === 'Enter') onOpen(p); }}
          />
        ))}
        {points[last] && active === null && (
          <text className="value" x={x(last)} y={y(points[last].score) - 11} textAnchor={points.length === 1 ? 'middle' : 'end'}>
            {percent(points[last].score)}
          </text>
        )}
      </svg>
      {chosen && active !== null && (
        <Tooltip x={x(active)} y={y(chosen.score)} width={width}>
          <strong>{percent(chosen.score)}</strong>
          <span>{chosen.title}</span>
          <span>{date(chosen.completedAt)}</span>
        </Tooltip>
      )}
    </div>
  );
}

/** Round limits for the axis of small whole numbers. */
export function ticks(max: number): number[] {
  const step = [1, 2, 5, 10, 20, 50, 100, 200, 500, 1000].find((s) => max / s <= 4) ?? Math.ceil(max / 4);
  const count = Math.max(1, Math.ceil(max / step));
  return Array.from({ length: count + 1 }, (_, i) => i * step);
}

/** Open risks at the end of each month, and the risks that were closed during it. */
export function RiskChart({ months }: { months: RiskMonth[] }) {
  const { t, month, number } = useText();
  const { frame, width } = useWidth();
  const [active, setActive] = useState<number | null>(null);
  const scale = ticks(Math.max(1, ...months.map((m) => Math.max(m.open, m.closed))));
  const top = scale.at(-1) ?? 1;
  const band = (width - Left - Right) / Math.max(months.length, 1);
  const bar = Math.min(16, (band - 8) / 2);
  const y = (v: number) => Top + (1 - v / top) * (Height - Top - Bottom);
  const every = band < 44 ? (band < 24 ? 3 : 2) : 1;
  const chosen = active === null ? undefined : months[active];
  const column = (x: number, value: number, series: string) =>
    value > 0 && (
      <path
        className={series}
        d={`M${x} ${y(0)}V${y(value) + Math.min(4, y(0) - y(value))}q0 -4 4 -4h${bar - 8}q4 0 4 4V${y(0)}z`}
      />
    );
  return (
    <div className="chart" ref={frame}>
      <Legend items={[{ color: 'series-1', label: t('chart.openRisks') }, { color: 'series-2', label: t('chart.closedRisks') }]} />
      <svg width={width} height={Height} role="group" aria-label={t('chart.riskMonths')}>
        {scale.map((v) => (
          <g key={v}>
            <line className={v === 0 ? 'axis' : 'grid'} x1={Left} x2={width - Right} y1={y(v)} y2={y(v)} />
            <text className="tick" x={Left - 6} y={y(v) + 4} textAnchor="end">
              {number(v)}
            </text>
          </g>
        ))}
        {months.map((m, i) => {
          const middle = Left + band * (i + 0.5);
          return (
            <g key={m.month}>
              {column(middle - bar - 1, m.open, 'series-1')}
              {column(middle + 1, m.closed, 'series-2')}
              {(months.length - 1 - i) % every === 0 && (
                <text className="tick" x={middle} y={Height - 6} textAnchor="middle">
                  {month(m.month)}
                </text>
              )}
              <rect
                className={active === i ? 'hit active' : 'hit'}
                x={Left + band * i}
                y={Top}
                width={band}
                height={Height - Top - Bottom}
                tabIndex={0}
                role="img"
                aria-label={`${month(m.month)}: ${t('chart.openRisks')} ${m.open}, ${t('chart.closedRisks')} ${m.closed}`}
                onPointerEnter={() => { setActive(i); }}
                onPointerLeave={() => { setActive(null); }}
                onFocus={() => { setActive(i); }}
                onBlur={() => { setActive(null); }}
              />
            </g>
          );
        })}
      </svg>
      {chosen && active !== null && (
        <Tooltip x={Left + band * (active + 0.5)} y={y(chosen.open) + 28} width={width}>
          <strong>{month(chosen.month)}</strong>
          <span>
            <span className="swatch series-1" /> {t('chart.openRisks')}: {number(chosen.open)}
          </span>
          <span>
            <span className="swatch series-2" /> {t('chart.closedRisks')}: {number(chosen.closed)}
          </span>
        </Tooltip>
      )}
    </div>
  );
}

/** Open risks by severity. Each row opens the same risks in the list. */
export function SeverityChart({ counts, to }: { counts: SeverityCount[]; to: (severity: string) => string }) {
  const { tk, number } = useText();
  const max = Math.max(1, ...counts.map((c) => c.count));
  return (
    <ul className="bars">
      {counts.map((c) => (
        <li key={c.severity}>
          <Link to={to(c.severity)}>
            <span className="bar-label">
              <span className={`severity-icon ${c.severity}`}>
                <Icon name={c.severity} size={16} />
              </span>
              {tk('severity', c.severity)}
            </span>
            <span className="track">
              <span className={`bar severity-${c.severity}`} style={{ width: `${(c.count / max) * 100}%` }} />
            </span>
            <span className="bar-value">{number(c.count)}</span>
          </Link>
        </li>
      ))}
    </ul>
  );
}

const Parts = ['met', 'partial', 'notMet', 'notAssessed'] as const;

/** Results of the controls of each category, and the weighted result as a number. */
export function CategoryChart({ categories, to }: { categories: CategoryResult[]; to: (key: string) => string }) {
  const { t, tk, percent } = useText();
  return (
    <div className="chart">
      <Legend items={Parts.map((p) => ({ color: `result-${p}`, label: tk('result', p) }))} />
      <ul className="bars categories">
        {categories.map((c) => {
          const total = Parts.reduce((sum, p) => sum + c[p], 0);
          const parts = Parts.filter((p) => c[p] > 0).map((p) => `${tk('result', p)} ${c[p]}`);
          return (
            <li key={c.key}>
              <Link to={to(c.key)} title={`${c.name}: ${parts.join(', ') || t('result.notApplicable')}`}>
                <span className="bar-label">{c.name}</span>
                <span className="track stacked">
                  {Parts.map((p) => c[p] > 0 && <span key={p} className={`bar result-${p}`} style={{ flexGrow: c[p] / Math.max(total, 1) }} />)}
                </span>
                <span className="bar-value">{percent(c.score)}</span>
                <span className="sr-only">{parts.join(', ')}</span>
              </Link>
            </li>
          );
        })}
      </ul>
    </div>
  );
}

export function Meter({ value, max, label }: { value: number; max: number; label: string }) {
  const share = max === 0 ? 0 : (value / max) * 100;
  return (
    <div className="meter" role="meter" aria-label={label} aria-valuemin={0} aria-valuemax={max} aria-valuenow={value}>
      <span className="bar series-1" style={{ width: `${share}%` }} />
    </div>
  );
}
