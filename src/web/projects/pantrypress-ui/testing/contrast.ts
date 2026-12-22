/*
 * WCAG 2.x contrast for opaque sRGB colors written as #rgb or #rrggbb, and the customization spec's color steps (5.3). A
 * test helper for both entry points' token specs (PP3.2, PPL.6's focus ring, PP7.4), outside the library's sources so it
 * is never packaged: the platform does its color math in tests and on the server (PP11.2), never in a component.
 */

// 0.04045 is the sRGB standard's threshold; WCAG's 0.03928 gives the same result for every 8-bit value.
function channel(value: number): number {
  const c = value / 255;
  return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
}

export function parseHex(hex: string): [number, number, number] {
  const match = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(hex.trim());
  if (!match) {
    throw new Error(`Not an opaque hex color: ${hex}`);
  }
  const digits = match[1].length === 3 ? [...match[1]].map((d) => d + d).join('') : match[1];
  return [0, 2, 4].map((i) => parseInt(digits.slice(i, i + 2), 16)) as [number, number, number];
}

export function relativeLuminance(hex: string): number {
  const [r, g, b] = parseHex(hex);
  return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
}

export function contrastRatio(a: string, b: string): number {
  const [light, dark] = [relativeLuminance(a), relativeLuminance(b)].sort((x, y) => y - x);
  return (light + 0.05) / (dark + 0.05);
}

function toHex(channels: number[]): string {
  return (
    '#' +
    channels
      .map((c) =>
        Math.min(255, Math.max(0, Math.round(c)))
          .toString(16)
          .padStart(2, '0'),
      )
      .join('')
  );
}

/** Spec 5.3's `mix(a, b, t)`: per channel a + (b - a) * t, rounded and clamped, written as lower-case #rrggbb. */
export function mix(a: string, b: string, t: number): string {
  const from = parseHex(a);
  const to = parseHex(b);
  return toHex(from.map((c, i) => c + (to[i] - c) * t));
}

/**
 * Spec 5.3's `towards`, as amended at PP7.4: step `color` towards `target` by 0.05 until it reaches `min` against every
 * one of `grounds` (the page and its raised surface), or until it is the target.
 */
export function towards(color: string, target: string, grounds: string[], min: number): string {
  let t = 0;
  let out = color;
  while (grounds.some((ground) => contrastRatio(out, ground) < min) && t < 1) {
    t += 0.05;
    out = mix(color, target, t);
  }
  return out;
}

/** Spec 5.3's `inkOn`: white or near-black, whichever reads better on `color`. */
export function inkOn(color: string): string {
  return contrastRatio(color, '#ffffff') >= contrastRatio(color, '#141414') ? '#ffffff' : '#141414';
}
