import { PageDataDocument } from './generated/page-data';

/**
 * Where page data comes from on the server. Provided only in the server config; the browser has none, so no component
 * and no browser code path can fetch (PP-D08: one page-data fetch per request, through the route resolver). The document
 * is the generated contract (PP7.2b), the same one PantryPress.Site serves from PP7.13.
 */
export abstract class PageDataSource {
  /** The page data for a path (no query or fragment), or null when the site has no page there. */
  abstract load(path: string): Promise<PageDataDocument | null>;
}
