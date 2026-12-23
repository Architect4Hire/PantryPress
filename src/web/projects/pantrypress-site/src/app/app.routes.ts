import { Routes } from '@angular/router';
import { pageDataResolver } from './page-data/page-data.resolver';

// Every page is a full document load (PP7.2): links on the public site are plain hrefs, so the router only matches the
// request's URL on the server and once more when the browser hydrates.
// The post page (PP7.6) answers at the root and, so the browser runs can prove that a page's own links stay on it, at one
// address below it (PP7.5), and the print page (PP7.9) below that; PP7.13a replaces them all with the site's routes.
const postPage = () => import('./post/post-page').then((m) => m.PostPageView);
const printPage = () => import('./post/print-page').then((m) => m.PrintPageView);

export const routes: Routes = [
  { path: '', loadComponent: postPage, resolve: { document: pageDataResolver } },
  { path: 'lemon-tart', loadComponent: postPage, resolve: { document: pageDataResolver } },
  // A recipe's print page (PP7.9), at the address the card's print link writes.
  { path: 'lemon-tart/print', loadComponent: printPage, resolve: { document: pageDataResolver } },
];
