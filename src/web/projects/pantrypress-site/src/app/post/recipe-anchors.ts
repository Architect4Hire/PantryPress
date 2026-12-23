/*
 * What a recipe card and its parts are named on a page (PP7.6, PP7.7, PP7.8). Here rather than beside any one of them,
 * because the slot, the card and its controls all name things under the same anchor, and each holds the others.
 */

/**
 * Whether an id is a recipe card's anchor - `recipe-1`, `recipe-2`, … - the family BodyAnchors keeps from every heading
 * of a body and from the frame. Page data names the anchor; the page writes it as an id only in that form, so a builder's
 * mistake can never give a card the frame's `main` or a heading's id.
 */
export function isCardAnchor(anchor: string): boolean {
  return /^recipe-[1-9][0-9]*$/.test(anchor);
}

/** A name under a card's anchor (`recipe-1-title`, `recipe-1-ingredients`); with no anchor, no name at all. */
export function cardId(anchor: string | null, part: string): string | null {
  return anchor === null ? null : `${anchor}-${part}`;
}
