import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

/**
 * Lets a navigation through only when AuthService holds a session. Otherwise it redirects to
 * /login and keeps the requested URL in ?returnUrl= so LoginPage can send the user back.
 *
 * This is a UX guard, not security: the backend still decides what each request may do
 * (GET /api/quotes/{id} stays public there).
 */
export const authGuard: CanActivateFn = (_route, state) => {
  if (inject(AuthService).isAuthenticated()) {
    return true;
  }
  return inject(Router).createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};
