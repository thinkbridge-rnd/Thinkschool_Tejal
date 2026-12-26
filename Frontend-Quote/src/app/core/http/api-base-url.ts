import { InjectionToken } from '@angular/core';
import { environment } from '../../../environments/environment';

/**
 * Base URL of the Quotes API: '/api' in development, the Azure Function's address in
 * production (see src/environments). The single place the URL comes from:
 * services build their request URLs from this token, never from string literals.
 */
export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => environment.apiBaseUrl,
});
