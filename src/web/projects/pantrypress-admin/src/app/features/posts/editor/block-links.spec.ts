import { readLink, type LinkProblem } from './block-links';

/** What the server's `BlockLinks.IsAllowed` checks first: printable ASCII and none of the characters RFC 3986 escapes. */
function serverCharactersAllow(href: string): boolean {
  return [...href].every((char) => {
    const code = char.charCodeAt(0);
    return char.length === 1 && code >= 0x21 && code <= 0x7e && !'\\"<>`{}|^'.includes(char);
  });
}

describe('reading a link address (PP5.7)', () => {
  it.each([
    ['https://example.com/pies', 'https://example.com/pies'],
    ['  https://example.com/pies  ', 'https://example.com/pies'],
    ['HTTPS://Example.COM/Pies', 'https://example.com/Pies'],
    ['http://example.com/', 'http://example.com/'],
    ['example.com', 'https://example.com/'],
    ['www.example.com/pies?kind=apple#crust', 'https://www.example.com/pies?kind=apple#crust'],
    ['//example.com/pies', 'https://example.com/pies'],
    ['localhost:4200/pies', 'https://localhost:4200/pies'],
    ['https://example.com/apple pie', 'https://example.com/apple%20pie'],
    ['https://example.com/crème?q=brûlée', 'https://example.com/cr%C3%A8me?q=br%C3%BBl%C3%A9e'],
    [
      'https://example.com/a"b<c>d`e{f}g|h^i',
      'https://example.com/a%22b%3Cc%3Ed%60e%7Bf%7Dg%7Ch%5Ei',
    ],
    ['https://example.com/?q="pie"', 'https://example.com/?q=%22pie%22'],
    ['https://example.com/#a b', 'https://example.com/#a%20b'],
    ['https://example.com/100%25', 'https://example.com/100%25'],
    ['https://bücher.example/', 'https://xn--bcher-kva.example/'],
    ['https://example.com/🍎', 'https://example.com/%F0%9F%8D%8E'],
    ['mailto:baker@example.com', 'mailto:baker@example.com'],
    ['MAILTO:baker@example.com?subject=Apple pie', 'mailto:baker@example.com?subject=Apple%20pie'],
    ['baker@example.com', 'mailto:baker@example.com'],
    ['mailto:a@example.com,b@example.com', 'mailto:a@example.com,b@example.com'],
  ])('reads %s as %s', (typed, href) => {
    const reading = readLink(typed);

    expect(reading).toEqual({ ok: true, href });
    expect(serverCharactersAllow(href)).toBe(true);
  });

  it.each<[string, LinkProblem]>([
    ['', 'empty'],
    ['   ', 'empty'],
    ['javascript:alert(1)', 'scheme'],
    ['JavaScript:alert(1)', 'scheme'],
    ['data:text/html,<b>x</b>', 'scheme'],
    ['ftp://example.com/', 'scheme'],
    ['tel:+15555550100', 'scheme'],
    ['vbscript:x', 'scheme'],
    ['https://user@example.com/', 'user-name'],
    ['https://user:secret@example.com/', 'user-name'],
    ['https://bank.example@evil.example/', 'user-name'],
    ['user@example.com/pies', 'user-name'],
    ['https://exa mple.com/', 'not-an-address'],
    ['https://', 'not-an-address'],
    ['mailto:', 'not-an-address'],
    ['mailto:nobody', 'not-an-address'],
    ['mailto:a@@example.com', 'not-an-address'],
    ['mailto:@example.com', 'not-an-address'],
    ['mailto:a@example.com/x', 'not-an-address'],
    [`https://example.com/${'a'.repeat(2048)}`, 'too-long'],
  ])('refuses %s (%s)', (typed, problem) => {
    expect(readLink(typed)).toEqual({ ok: false, problem });
  });

  it('takes an address exactly at the limit', () => {
    const base = 'https://example.com/';
    const href = base + 'a'.repeat(2048 - base.length);

    expect(readLink(href)).toEqual({ ok: true, href });
  });

  it('never gives back an address the server would refuse for its characters', () => {
    const controls = String.fromCharCode(0x00, 0x1f, 0x7f, 0xa0, 0x2028);
    const samples = [
      `https://e.com/${controls}`,
      'https://e.com/' + String.fromCharCode(0x5c) + 'path',
      'mailto:a@e.com?x=' + String.fromCharCode(0x09),
    ];
    for (const typed of samples) {
      const reading = readLink(typed);
      if (reading.ok) {
        expect(serverCharactersAllow(reading.href)).toBe(true);
      }
    }
  });

  it('reads its own answer back unchanged', () => {
    for (const typed of [
      'example.com/apple pie',
      'baker@example.com?subject=Pie',
      'https://bücher.example/ü',
    ]) {
      const first = readLink(typed);
      expect(first.ok).toBe(true);
      if (first.ok) {
        expect(readLink(first.href)).toEqual(first);
      }
    }
  });
});
