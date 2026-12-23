import { provideHttpClient, withFetch, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { provideRouter, withComponentInputBinding } from '@angular/router';

import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { retryInterceptor } from './core/http/retry.interceptor';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    // Zoneless is the default for new Angular 21 apps; declared explicitly so the
    // intent is visible. zone.js is not installed and not in the polyfills.
    provideZonelessChangeDetection(),
    provideRouter(routes, withComponentInputBinding()),
    // Order matters: authInterceptor is outermost, so it adds the token once and sees only
    // the final outcome; retryInterceptor re-sends that same authorized GET on transient failures.
    provideHttpClient(withFetch(), withInterceptors([authInterceptor, retryInterceptor])),
  ],
};
