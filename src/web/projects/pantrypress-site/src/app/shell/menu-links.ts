import { Link } from '../page-data/generated/page-data';

/*
 * What a menu may lead to (PP7.5): a path on the site itself, or an absolute `https:`, `http:` or `mailto:` address -
 * the body's rule (rendering.md) plus the site's own paths. Printable ASCII only, none of `" < > \` { } | ^` or a
 * backslash, and no user name before a host. Page data's `Link.href` is a plain string, so the frame checks it as
 * `siteAttributes` checks the root's options: anything else (`data:`, `javascript:`, `//other.host`) is dropped with its
 * label, never written. Angular's own check would only have marked a script address `unsafe:`.
 */

const SAFE_CHARACTERS = /^[!#-;=?-Z\]_a-z~]+$/;
const SITE_PATH = /^\/(?![/\\])/;
const WEB_ADDRESS = /^https?:\/\/[^/?#@]+(?:[/?#]|$)/i;
const MAIL_ADDRESS = /^mailto:[^/]/i;

/**
 * Whether this address is a path on the site itself: what a page may link to when nothing but its own page will do (the
 * recipe card's print page, PP7.7). Narrower than `isMenuHref`, which a menu's own links also allow off the site.
 */
export function isSitePath(href: string): boolean {
  return SAFE_CHARACTERS.test(href) && SITE_PATH.test(href);
}

/** Whether a menu may link to this address. */
export function isMenuHref(href: string): boolean {
  return (
    SAFE_CHARACTERS.test(href) &&
    (SITE_PATH.test(href) || WEB_ADDRESS.test(href) || MAIL_ADDRESS.test(href))
  );
}

/** The links a menu writes: page data's, in order, less any whose address it may not link to. */
export function menuLinks(links: readonly Link[]): readonly Link[] {
  return links.filter((link) => isMenuHref(link.href));
}
