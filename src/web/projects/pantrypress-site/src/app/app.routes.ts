import { Routes } from '@angular/router';
import { pageDataResolver } from './page-data/page-data.resolver';

// Every page is a full document load (PP7.2): links on the public site are plain hrefs, so the router only matches the
// request's URL on the server and once more when the browser hydrates.
export const routes: Routes = [
  {
    path: '',
    loadComponent: () => import('./hello/hello-page').then((m) => m.HelloPage),
    resolve: { document: pageDataResolver },
  },
];
