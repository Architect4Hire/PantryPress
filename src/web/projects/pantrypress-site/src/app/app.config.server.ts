import { mergeApplicationConfig, ApplicationConfig } from '@angular/core';
import { provideServerRendering, withRoutes } from '@angular/ssr';
import { appConfig } from './app.config';
import { serverRoutes } from './app.routes.server';
import { FakePageDataSource } from './page-data/fake-page-data-source';
import { PageDataSource } from './page-data/page-data';

// The page-data source exists only on the server: the browser reads what the server rendered with (TransferState) and
// never fetches (PP7.2). The fake stands in until PP7.13 fetches page data from PantryPress.Site.
const serverConfig: ApplicationConfig = {
  providers: [
    provideServerRendering(withRoutes(serverRoutes)),
    { provide: PageDataSource, useClass: FakePageDataSource },
  ],
};

export const config = mergeApplicationConfig(appConfig, serverConfig);
