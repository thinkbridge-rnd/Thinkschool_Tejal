import { ActivatedRouteSnapshot, ViewTransitionInfo } from '@angular/router';

const QUOTE_PAGES = new Set(['quotes', 'quotes/:id']);

/** Path of the deepest active route, e.g. 'quotes/:id'. */
function leafPath(snapshot: ActivatedRouteSnapshot): string | undefined {
  let route = snapshot;
  while (route.firstChild) {
    route = route.firstChild;
  }
  return route.routeConfig?.path;
}

/** True only for /quotes -> /quotes/:id and back; every other navigation gets no transition. */
export function isQuoteListDetailTransition({ from, to }: Pick<ViewTransitionInfo, 'from' | 'to'>): boolean {
  const fromPath = leafPath(from);
  const toPath = leafPath(to);
  return fromPath !== toPath && QUOTE_PAGES.has(fromPath ?? '') && QUOTE_PAGES.has(toPath ?? '');
}

/**
 * withViewTransitions() starts a transition for every navigation (with the browser's default
 * root cross-fade). Skipping it here keeps login, create, browse etc. instant.
 */
export function skipUnrelatedViewTransitions(info: ViewTransitionInfo): void {
  if (!isQuoteListDetailTransition(info)) {
    info.transition.skipTransition();
  }
}
