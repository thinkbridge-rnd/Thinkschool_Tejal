import { ActivatedRouteSnapshot } from '@angular/router';
import { isQuoteListDetailTransition, skipUnrelatedViewTransitions } from './view-transitions';

/** A root snapshot whose single child is the route with the given path (the shape Angular passes). */
function at(path: string | undefined): ActivatedRouteSnapshot {
  const leaf = { firstChild: null, routeConfig: path === undefined ? null : { path } };
  return { firstChild: leaf, routeConfig: null } as unknown as ActivatedRouteSnapshot;
}

describe('view transitions', () => {
  it('keeps the transition between the quotes list and a quote detail, both ways', () => {
    expect(isQuoteListDetailTransition({ from: at('quotes'), to: at('quotes/:id') })).toBe(true);
    expect(isQuoteListDetailTransition({ from: at('quotes/:id'), to: at('quotes') })).toBe(true);
  });

  it('skips every other navigation', () => {
    const cases: [string | undefined, string | undefined][] = [
      ['quotes', 'login'],
      ['login', 'quotes/:id'],
      ['quotes', 'browse'],
      ['create/signal', 'quotes'],
      ['quotes/:id', 'quotes/:id'], // another quote: same page
      [undefined, 'quotes'], // initial navigation
    ];
    for (const [from, to] of cases) {
      expect(isQuoteListDetailTransition({ from: at(from), to: at(to) }), `${from} -> ${to}`).toBe(false);
    }
  });

  it('calls skipTransition() only for unrelated navigations', () => {
    const transition = { skipTransition: vi.fn() } as unknown as ViewTransition;

    skipUnrelatedViewTransitions({ transition, from: at('quotes'), to: at('quotes/:id') });
    expect(transition.skipTransition).not.toHaveBeenCalled();

    skipUnrelatedViewTransitions({ transition, from: at('quotes'), to: at('login') });
    expect(transition.skipTransition).toHaveBeenCalledTimes(1);
  });
});
