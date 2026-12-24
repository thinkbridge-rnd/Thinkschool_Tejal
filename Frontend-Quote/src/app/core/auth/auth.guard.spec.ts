import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { logIn } from '../../../testing/auth';
import { authGuard } from './auth.guard';
import { AuthService } from './auth.service';

describe('authGuard', () => {
  let httpMock: HttpTestingController;
  const id = '00000000-0000-4000-8000-000000000007';

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  function runGuard(url: string) {
    return TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot),
    );
  }

  it('redirects a logged-out user to /login with the requested URL as returnUrl', () => {
    const result = runGuard(`/quotes/${id}`);

    expect(result).toBeInstanceOf(UrlTree);
    const tree = result as UrlTree;
    expect(tree.queryParams).toEqual({ returnUrl: `/quotes/${id}` });
    expect(TestBed.inject(Router).serializeUrl(tree)).toBe(`/login?returnUrl=%2Fquotes%2F${id}`);
  });

  it('lets a logged-in user through', async () => {
    await logIn(TestBed.inject(AuthService), httpMock);

    expect(runGuard(`/quotes/${id}`)).toBe(true);
  });

  it('redirects again once the user has logged out', async () => {
    const auth = TestBed.inject(AuthService);
    await logIn(auth, httpMock);
    auth.clearSession();

    expect(runGuard(`/quotes/${id}`)).toBeInstanceOf(UrlTree);
  });
});
