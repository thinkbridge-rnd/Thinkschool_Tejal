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
    path: 'browse',
    title: 'Browse quotes',
    loadComponent: () => import('./features/quotes/components/quote-browser').then((m) => m.QuoteBrowser),
  },
  { path: '**', redirectTo: 'quotes' },
];
