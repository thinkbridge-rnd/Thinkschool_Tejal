import { Location } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { filter, map } from 'rxjs';
import { AuthService } from './core/auth/auth.service';
import { LoginPanel } from './core/auth/login-panel';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, LoginPanel],
  templateUrl: './app.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class App {
  protected readonly auth = inject(AuthService);

  /** Current URL. Starts from the address bar, so opening /login directly never flashes the header. */
  protected readonly url = toSignal(
    inject(Router).events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map((event) => event.urlAfterRedirects),
    ),
    { initialValue: inject(Location).path() },
  );

  /** /login has its own full-page layout, so the app header is hidden there. */
  protected readonly onLoginPage = computed(() => /^\/login(?:[/?#]|$)/.test(this.url()));
  /** One nav link covers both create pages, which routerLinkActive cannot express. */
  protected readonly onCreatePage = computed(() => this.url().startsWith('/create/'));

  /** Small screens only: whether the collapsed navigation is open. */
  protected readonly menuOpen = signal(false);
}
