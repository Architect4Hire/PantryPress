import { Routes } from '@angular/router';
import { pageDataResolver } from './page-data/page-data.resolver';

// Every page is a full document load (PP7.2): links on the public site are plain hrefs, so the router only matches the
// request's URL on the server and once more when the browser hydrates.
// The post page (PP7.6) answers at the root and, so the browser runs can prove that a page's own links stay on it, at one
// address below it (PP7.5); PP7.13a replaces both with the site's routes.
const postPage = () => import('./post/post-page').then((m) => m.PostPageView);

export const routes: Routes = [
  { path: '', loadComponent: postPage, resolve: { document: pageDataResolver } },
  { path: 'lemon-tart', loadComponent: postPage, resolve: { document: pageDataResolver } },
];
