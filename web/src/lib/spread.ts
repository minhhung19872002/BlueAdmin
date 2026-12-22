/** Moves positions apart until each is at least `gap` from the next, inside [min, max] when they fit. Keeps the given order of the result. */
export function spread(ys: number[], gap: number, min: number, max: number): number[] {
  const order = ys.map((y, i) => ({ y, i })).sort((a, b) => a.y - b.y || a.i - b.i);
  order.forEach((p, k) => {
    p.y = Math.max(p.y, k === 0 ? min : order[k - 1].y + gap);
  });
  for (let k = order.length - 1; k >= 0; k--) order[k].y = Math.min(order[k].y, k === order.length - 1 ? max : order[k + 1].y - gap);
  const out = [...ys];
  order.forEach((p) => (out[p.i] = p.y));
  return out;
}
