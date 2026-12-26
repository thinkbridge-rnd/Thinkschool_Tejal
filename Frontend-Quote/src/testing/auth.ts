import { HttpTestingController } from '@angular/common/http/testing';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../app/core/auth/auth.service';

/** Unsigned token with the given claims; the client never verifies signatures. */
export function fakeJwt(claims: object): string {
  const encode = (value: object) =>
    btoa(JSON.stringify(value)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(claims)}.signature`;
}

/**
 * Logs in through the real AuthService.login(): answers its POST /api/auth/login like the
 * backend does, so tests exercise the actual session signal instead of a fake flag.
 */
export async function logIn(
  auth: AuthService,
  httpMock: HttpTestingController,
  baseUrl = '/api',
): Promise<void> {
  const done = firstValueFrom(auth.login('reader@piece2.local', 'pw'));
  httpMock
    .expectOne(`${baseUrl}/auth/login`)
    .flush({ access_token: fakeJwt({ scope: 'quotes.write' }), refresh_token: 'refresh-1', expires_in: 900 });
  await done;
}
