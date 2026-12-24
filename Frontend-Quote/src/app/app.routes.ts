import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'quotes' },
  {
    path: 'quotes',
    title: 'Quotes',
    loadComponent: () => import('./features/quotes/components/quote-list').then((m) => m.QuoteList),
  },
  {
    path: 'quotes/:id',
    title: 'Quote',
    // The guard runs before the lazy chunk is fetched, so a logged-out user never downloads it.
    canActivate: [authGuard],
    loadComponent: () => import('./features/quotes/components/quote-detail').then((m) => m.QuoteDetail),
  },
  {
    path: 'login',
    title: 'Log in',
    loadComponent: () => import('./core/auth/login-page').then((m) => m.LoginPage),
  },
  {
    path: 'create/reactive',
    title: 'Original form (Reactive Forms)',
    data: { variant: 'reactive' },
    loadComponent: () => import('./features/quotes/components/create-quote-page').then((m) => m.CreateQuotePage),
  },
  {
    path: 'create/signal',
    title: 'Signal form (preview API)',
    data: { variant: 'signal' },
    loadComponent: () => import('./features/quotes/components/create-quote-page').then((m) => m.CreateQuotePage),
  },
  {
    path: 'browse',
    title: 'Browse quotes',
    loadComponent: () => import('./features/quotes/components/quote-browser').then((m) => m.QuoteBrowser),
  },
  { path: '**', redirectTo: 'quotes' },
];
