import { memo } from 'react';
import type { SymbolDef, SymbolPrimitive } from '../cad/types';
import { symbolBounds } from '../cad/symbols';

function arcPath(pr: SymbolPrimitive): string | null {
  const pts = pr.pts ?? [];
  if (pts.length === 0) return null;
  const cx = pts[0][0];
  const cy = pts[0][1];
  const r = pr.r ?? 0;
  const start = ((pr.start ?? 0) * Math.PI) / 180;
  const sweep = ((pr.sweep ?? 90) * Math.PI) / 180;
  const x1 = cx + r * Math.cos(start);
  const y1 = cy + r * Math.sin(start);
  const x2 = cx + r * Math.cos(start + sweep);
  const y2 = cy + r * Math.sin(start + sweep);
  const large = Math.abs(pr.sweep ?? 90) > 180 ? 1 : 0;
  const sweepFlag = (pr.sweep ?? 90) >= 0 ? 1 : 0;
  return `M ${x1} ${y1} A ${r} ${r} 0 ${large} ${sweepFlag} ${x2} ${y2}`;
}

/** Stroke width in screen pixels so icons stay crisp whatever the symbol scale. */
function strokeWidth(pr: SymbolPrimitive): number {
  return (pr.w ?? 0.42) >= 0.7 ? 1.9 : 1.3;
}

export const SymbolGlyph = memo(function SymbolGlyph({
  def,
  className,
  showPins = true
}: {
  def: SymbolDef;
  className?: string;
  showPins?: boolean;
}) {
  const b = symbolBounds(def);
  const pad = Math.max(2.5, Math.min(b.maxX - b.minX, b.maxY - b.minY) * 0.08);
  const minX = b.minX - pad;
  const minY = b.minY - pad;
  const w = Math.max(b.maxX - b.minX + pad * 2, 1);
  const h = Math.max(b.maxY - b.minY + pad * 2, 1);
  return (
    <svg
      className={className}
      viewBox={`${minX} ${minY} ${w} ${h}`}
      preserveAspectRatio="xMidYMid meet"
      aria-hidden="true"
    >
      <g fill="none" stroke="currentColor" strokeLinecap="round" strokeLinejoin="round">
        {(def.primitives ?? []).map((pr, i) => {
          const pts = pr.pts ?? [];
          if (pr.kind === 'line' && pts.length >= 2) {
            return (
              <line
                key={i}
                x1={pts[0][0]}
                y1={pts[0][1]}
                x2={pts[1][0]}
                y2={pts[1][1]}
                strokeWidth={strokeWidth(pr)}
                vectorEffect="non-scaling-stroke"
              />
            );
          }
          if (pr.kind === 'polyline' && pts.length >= 2) {
            return (
              <polyline
                key={i}
                points={pts.map((p) => `${p[0]},${p[1]}`).join(' ')}
                fill={pr.filled ? 'currentColor' : 'none'}
                strokeWidth={strokeWidth(pr)}
                vectorEffect="non-scaling-stroke"
              />
            );
          }
          if (pr.kind === 'rect' && pts.length >= 2) {
            const x = Math.min(pts[0][0], pts[1][0]);
            const y = Math.min(pts[0][1], pts[1][1]);
            const rw = Math.abs(pts[1][0] - pts[0][0]);
            const rh = Math.abs(pts[1][1] - pts[0][1]);
            return (
              <rect
                key={i}
                x={x}
                y={y}
                width={rw}
                height={rh}
                fill={pr.filled ? 'currentColor' : 'none'}
                strokeWidth={strokeWidth(pr)}
                vectorEffect="non-scaling-stroke"
              />
            );
          }
          if (pr.kind === 'circle' && pts.length >= 1) {
            return (
              <circle
                key={i}
                cx={pts[0][0]}
                cy={pts[0][1]}
                r={pr.r ?? 0}
                fill={pr.filled ? 'currentColor' : 'none'}
                strokeWidth={strokeWidth(pr)}
                vectorEffect="non-scaling-stroke"
              />
            );
          }
          if (pr.kind === 'arc') {
            const d = arcPath(pr);
            return d ? (
              <path key={i} d={d} strokeWidth={strokeWidth(pr)} vectorEffect="non-scaling-stroke" />
            ) : null;
          }
          if (pr.kind === 'text' && pts.length >= 1) {
            return (
              <text
                key={i}
                x={pts[0][0]}
                y={pts[0][1]}
                fontSize={pr.h ?? 2.5}
                fontFamily="Manrope, Arial, sans-serif"
                fontWeight={600}
                fill="currentColor"
                stroke="none"
              >
                {pr.text}
              </text>
            );
          }
          return null;
        })}
        {showPins &&
          (def.connectionPoints ?? []).map((pin) => (
            <circle
              key={`pin-${pin.id}`}
              cx={pin.position[0]}
              cy={pin.position[1]}
              r={0.55}
              fill="#e11d48"
              stroke="none"
            />
          ))}
      </g>
    </svg>
  );
});
