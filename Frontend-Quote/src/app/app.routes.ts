import { Routes } from '@angular/router';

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
    loadComponent: () => import('./features/quotes/components/quote-detail').then((m) => m.QuoteDetail),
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
