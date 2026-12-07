import { Routes } from '@angular/router';
import { unsavedNameGuard } from '../account/unsaved-name-guard';
import { leavingPhotosGuard } from '../media/leaving-photos-guard';
import { unsavedPostGuard } from '../posts/unsaved-post-guard';

/**
 * Everything signed in, under `/dashboard` (PP-D19, PPL.2). Rendered in the browser only, never prerendered, and behind
 * the session guard on its parent (PP3.8). Every address under it matches here - an unknown one gets the dashboard's
 * not-found page - so the guard runs for all of them, and an anonymous visitor is sent to sign in rather than told what
 * exists.
 *
 * The shell (PP3.9) holds every screen. A site's screens are under `sites/{siteSlug}`, as the API's are, so a slug never
 * sits beside a word of the dashboard's own (`join`, `account`) where a site could take the same word. What belongs to
 * the account rather than to a site is under `account` (PP5.19b).
 */
const routes: Routes = [
  {
    path: '',
    loadComponent: () => import('./dashboard-shell').then((m) => m.DashboardShell),
    children: [
      {
        path: '',
        pathMatch: 'full',
        title: 'Your sites - PantryPress',
        loadComponent: () => import('./dashboard-home').then((m) => m.DashboardHome),
      },
      {
        path: 'join',
        title: 'Join a site - PantryPress',
        loadComponent: () => import('./join-site').then((m) => m.JoinSite),
      },
      {
        // The account's own screens (PP5.19b): one name for every blog, so this sits beside no site. The security page
        // that account emails link to (`account/security`) is not built yet, and meets the not-found screen below.
        path: 'account',
        title: 'Your name - PantryPress',
        loadComponent: () => import('../account/your-name').then((m) => m.YourName),
        canDeactivate: [unsavedNameGuard],
      },
      {
        path: 'sites/:siteSlug',
        loadComponent: () => import('./site-area').then((m) => m.SiteArea),
        children: [
          {
            path: '',
            pathMatch: 'full',
            title: 'Your site - PantryPress',
            loadComponent: () => import('./site-home').then((m) => m.SiteHome),
          },
          {
            // No route title: the router would put it back on every search, filter, or tab change, dropping the site's
            // name; the screen sets its own (PP4.12b).
            path: 'recipes',
            loadComponent: () => import('../recipes/recipe-library').then((m) => m.RecipeLibrary),
          },
          {
            // `new` for a recipe not made yet, or the recipe's id (PP4.13). One route for both, so the screen stays the
            // same one when a new recipe is given its address. No route title: the screen sets its own, with the recipe's.
            path: 'recipes/:recipeId',
            loadComponent: () => import('../recipes/recipe-editor').then((m) => m.RecipeEditor),
          },
          {
            // No route title: the screen sets its own, with the site's name (PP5.11).
            path: 'posts',
            loadComponent: () => import('../posts/post-list').then((m) => m.PostList),
          },
          {
            // `new` for a post not made yet, or the post's id (PP5.11). One route for both, as a recipe's, so the screen
            // stays the same one when a new post is given its address. Leaving with a change not saved yet asks first.
            path: 'posts/:postId',
            loadComponent: () => import('../posts/post-editor').then((m) => m.PostEditor),
            canDeactivate: [unsavedPostGuard],
          },
          {
            // The site's photos (PP6.9). No route title: the screen sets its own, with the site's name.
            path: 'media',
            loadComponent: () => import('../media/photo-library').then((m) => m.PhotoLibrary),
            canDeactivate: [leavingPhotosGuard],
          },
          {
            path: '**',
            title: 'Page not found - PantryPress',
            loadComponent: () => import('./dashboard-not-found').then((m) => m.DashboardNotFound),
          },
        ],
      },
      {
        path: '**',
        title: 'Page not found - PantryPress',
        loadComponent: () => import('./dashboard-not-found').then((m) => m.DashboardNotFound),
      },
    ],
  },
];

export default routes;
