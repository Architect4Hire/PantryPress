import { BLOCK_DOCUMENT_LIMITS } from '../../../core/posts/block-document';

/** Why an address cannot be a link. Each has its own words (`LINK_PROBLEMS`). */
export type LinkProblem = 'empty' | 'scheme' | 'user-name' | 'not-an-address' | 'too-long';

export type LinkReading =
  | { readonly ok: true; readonly href: string }
  | { readonly ok: false; readonly problem: LinkProblem };

/** What the link dialog says for each problem, in the blogger's words. */
export const LINK_PROBLEMS: Readonly<Record<LinkProblem, string>> = {
  empty: 'Type the address the link goes to.',
  scheme:
    'A link can go to a web address, like https://example.com, or to an email address, like you@example.com.',
  'user-name':
    'This address has a name and an @ before the website, which can hide where it really goes. Leave that part out.',
  'not-an-address': "That doesn't look like a web address or an email address.",
  'too-long': `That address is too long. Use one under ${BLOCK_DOCUMENT_LIMITS.maxLinkLength.toLocaleString('en-US')} characters.`,
};

// RFC 3986 never allows these unescaped, and the server refuses them (`BlockLinks`), so they are percent-encoded here.
const ENCODED = new Set(['"', '<', '>', '`', '{', '}', '|', '^', '\\']);
const KNOWN_SCHEME = /^(https?):\/\//i;
const MAILTO = /^mailto:/i;
const ANY_SCHEME = /^[a-z][a-z0-9+.-]*:/i;

/**
 * Makes what the blogger typed or pasted into an address the server accepts (PP5.7; the server's `BlockLinks` is the
 * authority, PP5.2): trimmed; `https://` added when no scheme is given, or `mailto:` for a bare email address; the scheme
 * spelled in lower case; the host in its ASCII form; and every character outside printable ASCII, white space, and
 * those RFC 3986 never allows unescaped, percent-encoded as UTF-8. Anything else is refused, never guessed at: another
 * scheme (`javascript:`, `data:`, `ftp:`), a user name before the host, or an address longer than the limit.
 */
export function readLink(typed: string): LinkReading {
  const text = typed.trim();
  if (text === '') {
    return { ok: false, problem: 'empty' };
  }
  const href = MAILTO.test(text)
    ? readMail(text.slice('mailto:'.length))
    : KNOWN_SCHEME.test(text)
      ? readWeb(text)
      : hasOtherScheme(text)
        ? ({ ok: false, problem: 'scheme' } as const)
        : looksLikeMail(text)
          ? readMail(text)
          : readWeb(`https://${text.replace(/^\/\//, '')}`);
  if (!href.ok) {
    return href;
  }
  return href.href.length > BLOCK_DOCUMENT_LIMITS.maxLinkLength
    ? { ok: false, problem: 'too-long' }
    : href;
}

/** `example.com:8080/pies` names a port, not a scheme: a scheme's colon is never followed by a digit. */
function hasOtherScheme(text: string): boolean {
  const scheme = ANY_SCHEME.exec(text);
  return scheme !== null && !/^\d/.test(text.slice(scheme[0].length));
}

function looksLikeMail(text: string): boolean {
  return /^[^\s/@:]+@[^\s/@:]+$/.test(text);
}

function readWeb(text: string): LinkReading {
  const scheme = KNOWN_SCHEME.exec(text)![1].toLowerCase();
  const rest = text.slice(text.indexOf('//') + 2);
  // The authority as written, before the parser reads it, as the server does: a user name is refused, never dropped.
  const authority = rest.split(/[/?#\\]/, 1)[0];
  if (authority.includes('@')) {
    return { ok: false, problem: 'user-name' };
  }
  let url: URL;
  try {
    url = new URL(`${scheme}://${rest}`);
  } catch {
    return { ok: false, problem: 'not-an-address' };
  }
  if (url.username !== '' || url.password !== '' || url.hostname === '') {
    return { ok: false, problem: url.hostname === '' ? 'not-an-address' : 'user-name' };
  }
  return { ok: true, href: encodeDisallowed(url.href) };
}

function readMail(text: string): LinkReading {
  const address = encodeDisallowed(text);
  const query = address.indexOf('?');
  const to = query < 0 ? address : address.slice(0, query);
  const recipients = to.split(',');
  const readable =
    to !== '' &&
    recipients.every((recipient) => {
      const at = recipient.indexOf('@');
      return (
        at > 0 &&
        at < recipient.length - 1 &&
        recipient.indexOf('@', at + 1) < 0 &&
        !recipient.includes('/')
      );
    });
  return readable
    ? { ok: true, href: `mailto:${address}` }
    : { ok: false, problem: 'not-an-address' };
}

/** Percent-encodes, as UTF-8, every character the server would refuse; `%` itself is left as written. */
function encodeDisallowed(text: string): string {
  let out = '';
  for (const char of text) {
    const code = char.codePointAt(0)!;
    const printable = code >= 0x21 && code <= 0x7e && !ENCODED.has(char);
    out += printable ? char : utf8Escape(char);
  }
  return out;
}

function utf8Escape(char: string): string {
  // A lone surrogate has no UTF-8 form; the replacement character's is used, so nothing unreadable is sent.
  const code = char.codePointAt(0)!;
  const encoded = code >= 0xd800 && code <= 0xdfff ? String.fromCodePoint(0xfffd) : char;
  return [...new TextEncoder().encode(encoded)]
    .map((byte) => `%${byte.toString(16).toUpperCase().padStart(2, '0')}`)
    .join('');
}
