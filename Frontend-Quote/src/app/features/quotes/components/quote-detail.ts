import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { toApiError } from '../../../core/http/api-error';
import { Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';

type DetailState =
  | { readonly status: 'loading' }
  | { readonly status: 'loaded'; readonly quote: Quote }
  | { readonly status: 'not-found' }
  | { readonly status: 'error'; readonly message: string };

/** Route: /quotes/:id. The id arrives as a signal input (withComponentInputBinding). */
@Component({
  selector: 'app-quote-detail',
  imports: [DatePipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <p><a routerLink="/quotes">← Back to all quotes</a></p>

    @switch (state().status) {
      @case ('loading') {
        <p class="muted" data-testid="loading">Loading quote…</p>
      }
      @case ('not-found') {
        <div class="error" role="alert" data-testid="not-found">
          <p>Quote not found. It may have been deleted, or the link is wrong.</p>
        </div>
      }
      @case ('error') {
        <div class="error" role="alert" data-testid="error">
          <p>{{ errorMessage() }}</p>
          <button type="button" (click)="retry()">Retry</button>
        </div>
      }
      @default {
        @if (selectedQuote(); as quote) {
          <article class="quote detail" data-testid="quote">
            <blockquote>“{{ quote.text }}”</blockquote>
            <p class="author">— {{ quote.author }}</p>
            <dl>
              <dt>Id</dt>
              <dd><code>{{ quote.id }}</code></dd>
              <dt>Created</dt>
              <dd>{{ quote.createdAt ? (quote.createdAt | date: 'medium') : 'Unknown' }}</dd>
              @if (quote.tag) {
                <dt>Tag</dt>
                <dd>{{ quote.tag }} ({{ quote.category }})</dd>
              }
            </dl>
          </article>
        }
      }
    }
  `,
})
export class QuoteDetail {
  private readonly api = inject(QuoteApiService);

  readonly id = input.required<string>();
  private readonly attempt = signal(0);

  /** Re-fetches whenever the id changes or Retry is pressed; switchMap drops stale responses. */
  protected readonly state = toSignal(
    toObservable(computed(() => ({ id: this.id(), attempt: this.attempt() }))).pipe(
      switchMap(({ id }) =>
        this.api.getById(id).pipe(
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
