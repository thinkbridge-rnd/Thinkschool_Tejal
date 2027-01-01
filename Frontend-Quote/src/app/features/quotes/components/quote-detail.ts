import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { toApiError } from '../../../core/http/api-error';
import { Quote, isQuoteId } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';

type DetailState =
  | { readonly status: 'loading' }
  | { readonly status: 'loaded'; readonly quote: Quote }
  | { readonly status: 'not-found' }
  | { readonly status: 'invalid-id' }
  | { readonly status: 'error'; readonly message: string };

/** Route: /quotes/:id (guarded by authGuard). The id is read from ActivatedRoute's paramMap. */
@Component({
  selector: 'app-quote-detail',
  imports: [DatePipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  // vt-quote-content: shared view-transition-name with the list (see styles.css).
  host: { class: 'quote-page vt-quote-content' },
  templateUrl: './quote-detail.html',
})
export class QuoteDetail {
  private readonly api = inject(QuoteApiService);

  /**
   * The :id route parameter. paramMap (not the snapshot) because the router reuses this
   * component when only the id changes, e.g. /quotes/a -> /quotes/b.
   */
  private readonly id = toSignal(inject(ActivatedRoute).paramMap.pipe(map((params) => params.get('id') ?? '')), {
    requireSync: true,
  });
  private readonly attempt = signal(0);

  /** Re-fetches whenever the id changes or Retry is pressed; switchMap drops stale responses. */
  protected readonly state = toSignal(
    toObservable(computed(() => ({ id: this.id(), attempt: this.attempt() }))).pipe(
      switchMap(({ id }) =>
        // A malformed id can never match the API's {id:guid} route, so no request is sent.
        !isQuoteId(id)
          ? of<DetailState>({ status: 'invalid-id' })
          : this.api.getById(id).pipe(
              map((quote): DetailState => ({ status: 'loaded', quote })),
              catchError((err: unknown) => {
                const error = toApiError(err);
                return of<DetailState>(
                  error.status === 404 ? { status: 'not-found' } : { status: 'error', message: error.message },
                );
              }),
              startWith<DetailState>({ status: 'loading' }),
            ),
      ),
    ),
    { initialValue: { status: 'loading' } as DetailState },
  );

  protected readonly selectedQuote = computed(() => {
    const state = this.state();
    return state.status === 'loaded' ? state.quote : null;
  });

  protected readonly errorMessage = computed(() => {
    const state = this.state();
    return state.status === 'error' ? state.message : '';
  });

  protected retry(): void {
    this.attempt.update((n) => n + 1);
  }
}
