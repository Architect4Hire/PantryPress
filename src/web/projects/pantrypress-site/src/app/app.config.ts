import { APP_BASE_HREF } from '@angular/common';
import { ApplicationConfig, provideBrowserGlobalErrorListeners } from '@angular/core';
import { provideClientHydration } from '@angular/platform-browser';
import { provideRouter, withComponentInputBinding } from '@angular/router';
import { routes } from './app.routes';

// Zoneless is Angular's default (no zone.js in the workspace). Incremental hydration is on by default in Angular 22
// (PP7.2): pages stay server HTML and only @defer (hydrate on …) islands hydrate (PP-D08). The resolver hands each page
// its page data as a component input; query parameters never bind (PP7.2 review), so a reader's query string can set
// nothing on a page (ARCH-005).
//
// The document has no <base> (PP7.5): a fragment link such as the skip link's `#main` resolves against the base, so
// with `<base href="/">` it would lead every page but the home page back to the home page. The router is told its base
// here instead, and the build writes its files' addresses from the root (`deployUrl`).
export const appConfig: ApplicationConfig = {
  providers: [
    { provide: APP_BASE_HREF, useValue: '/' },
    provideBrowserGlobalErrorListeners(),
    provideRouter(routes, withComponentInputBinding({ queryParams: false })),
    provideClientHydration(),
  ],
};
