/*
 * What the token specs call a literal color (PP3.2, PP7.4): a test helper for both entry points, never packaged. Colors
 * live only in the token sheets' light and dark values; every other style source is scanned with these.
 */

// A literal color anywhere: hex or a color function. In a style sheet, where copy cannot trip it, a named color too.
export const literalColor =
  /#[0-9a-f]{3,8}\b|\b(?:rgba?|hsla?|hwb|lab|lch|oklab|oklch|color|color-mix|light-dark)\(/i;
const namedColors = [
  'aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown burlywood',
  'cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod darkgray',
  'darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen',
  'darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue',
  'firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew',
  'hotpink indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan',
  'lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen lightskyblue',
  'lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen magenta maroon mediumaquamarine',
  'mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue mediumspringgreen mediumturquoise',
  'mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite navy oldlace olive olivedrab orange',
  'orangered orchid palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum',
  'powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna',
  'silver skyblue slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato turquoise violet',
  'wheat white whitesmoke yellow yellowgreen canvas canvastext linktext visitedtext activetext buttonface',
  'buttontext buttonborder field fieldtext highlight highlighttext selecteditem selecteditemtext mark marktext',
  'graytext accentcolor accentcolortext',
]
  .join(' ')
  .split(' ');
export const namedColor = new RegExp(`(?<![\\w-])(?:${namedColors.join('|')})(?![\\w-])`, 'i');

/** The values of a style sheet's declarations, so a selector such as `.field` or `mark` is never read as a color. */
function declarationValues(sheet: string): string[] {
  return [...sheet.matchAll(/:\s*([^;{}]+)[;}]/g)].map((match) => match[1]);
}

export const namesAColor = (sheet: string): boolean =>
  declarationValues(sheet).some((value) => namedColor.test(value));

/**
 * The style a source holds, as declarations a scan can read (PP7.4a): a style sheet's whole text; otherwise a template's
 * `style` attributes, `[style]`, `[style.x]`, and `[ngStyle]` bindings (in a template or a host), SVG `fill`, `stroke`,
 * and `*-color` attributes, and every string of a component's `styles`, each wrapped so its last declaration ends.
 */
export function styleTextOf(file: string, text: string): string {
  if (/\.s?css$/.test(file)) {
    return text;
  }
  const value = String.raw`\s*[=:]\s*(?:"([^"]*)"|'([^']*)')`;
  const styles = /\bstyles\s*:\s*(\[[^\]]*\]|`[^`]*`|'[^']*'|"[^"]*")/g;
  const parts = [
    ...[
      ...text.matchAll(new RegExp(String.raw`[\s'"\[](?:style|ngStyle)\]?['"]?` + value, 'g')),
    ].map((m) => `x: ${m[1] ?? m[2]}`),
    ...[...text.matchAll(new RegExp(String.raw`\[style\.([\w-]+)\]['"]?` + value, 'g'))].map(
      (m) => `${m[1]}: ${m[2] ?? m[3]}`,
    ),
    ...[...text.matchAll(new RegExp(String.raw`\s(fill|stroke|[\w-]*-color)` + value, 'g'))].map(
      (m) => `${m[1]}: ${m[2] ?? m[3]}`,
    ),
    ...[...text.matchAll(styles)].flatMap((m) =>
      [...m[1].matchAll(/`([^`]*)`|'([^']*)'|"([^"]*)"/g)].map((s) => s[1] ?? s[2] ?? s[3]),
    ),
  ];
  return parts.map((part) => `x{${part}}`).join('\n');
}

/**
 * Whether a source writes a color anywhere but the token sheets: a hex or a color function anywhere (comments aside,
 * and never a `#fragment` link), or a named color in what it styles.
 */
export function hasLiteralColor(file: string, text: string): boolean {
  const code = text
    .replace(/\/\*[\s\S]*?\*\//g, '')
    .replace(/\b(?:href|fragment)\s*=\s*(["'])#[^"']*\1/g, '')
    .replace(/&#x?[0-9a-f]+;/gi, '');
  return literalColor.test(code) || namesAColor(styleTextOf(file, code));
}
