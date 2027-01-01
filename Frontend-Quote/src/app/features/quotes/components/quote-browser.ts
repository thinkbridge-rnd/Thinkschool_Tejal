import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Observable, Subject, catchError, map, of, switchMap, tap } from 'rxjs';
import { ApiError, fieldErrorMessages, toApiError } from '../../../core/http/api-error';
import { PagedQuotes, Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';

const PAGE_SIZE = 10;

/** A request that finished either way; errors become values so the stream stays alive. */
type Outcome<T> = { readonly ok: true; readonly value: T } | { readonly ok: false; readonly error: ApiError };

function settle<T>(request: Observable<T>): Observable<Outcome<T>> {
  return request.pipe(
    map((value): Outcome<T> => ({ ok: true, value })),
    catchError((err: unknown) => of<Outcome<T>>({ ok: false, error: toApiError(err) })),
  );
}

/**
 * Read-only list-and-detail view (route: /browse). Both GET endpoints are public.
 * Requests flow through Subjects + switchMap, so only the latest page / selection
 * can ever write its result into the signals below.
 */
@Component({
  selector: 'app-quote-browser',
  imports: [DatePipe],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './quote-browser.html',
})
export class QuoteBrowser {
  private readonly quotesApi = inject(QuoteApiService);

  // --- List state ---
  protected readonly quotes = signal<readonly Quote[]>([]);
  protected readonly page = signal(1);
  protected readonly totalPages = signal(0);
  protected readonly listLoading = signal(false);
  protected readonly listError = signal<ApiError | null>(null);
  protected readonly listFieldErrors = computed(() => fieldErrorMessages(this.listError()));

  protected readonly hasPrevious = computed(() => this.page() > 1);
  protected readonly hasNext = computed(() => this.page() < this.totalPages());
  protected readonly pageInfo = computed(() =>
    this.totalPages() === 0 ? 'No pages' : `Page ${this.page()} of ${this.totalPages()}`,
  );

  // --- Detail state ---
  protected readonly selectedId = signal<string | null>(null);
  protected readonly selectedQuote = signal<Quote | null>(null);
  protected readonly detailLoading = signal(false);
  protected readonly detailError = signal<ApiError | null>(null);

  private readonly pageRequests = new Subject<number>();
  private readonly selections = new Subject<string>();

  constructor() {
    this.pageRequests
      .pipe(
        tap((page) => {
          this.page.set(page);
          this.listLoading.set(true);
          this.listError.set(null);
        }),
        // A newer page request cancels the older HTTP call, so its response can never land.
        switchMap((page) => settle(this.quotesApi.getPage(page, PAGE_SIZE))),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.showPage(outcome));

    this.selections
      .pipe(
        tap((id) => {
          this.selectedId.set(id);
          this.selectedQuote.set(null);
          this.detailLoading.set(true);
          this.detailError.set(null);
        }),
        // Selecting B while A is in flight unsubscribes from A: A's late response is discarded.
        switchMap((id) => settle(this.quotesApi.getById(id))),
        takeUntilDestroyed(),
      )
      .subscribe((outcome) => this.showDetail(outcome));

    this.loadPage(1);
  }

  protected loadPage(page: number): void {
    this.pageRequests.next(Math.max(page, 1));
  }

  protected select(id: string): void {
    this.selections.next(id);
  }

  protected retryDetail(): void {
    const id = this.selectedId();
    if (id !== null) {
      this.selections.next(id);
    }
  }

  private showPage(outcome: Outcome<PagedQuotes>): void {
    this.listLoading.set(false);
    if (!outcome.ok) {
      this.listError.set(outcome.error);
      return;
    }
    // The API answers 200 with no items for a page past the end (e.g. its last quote was
    // deleted since the previous load): show the last real page instead of an empty list.
    const lastPage = Math.max(outcome.value.totalPages, 1);
    if (outcome.value.items.length === 0 && this.page() > lastPage) {
      this.loadPage(lastPage);
      return;
    }
    this.quotes.set(outcome.value.items);
    this.totalPages.set(outcome.value.totalPages);
  }

  private showDetail(outcome: Outcome<Quote>): void {
    this.detailLoading.set(false);
    if (outcome.ok) {
      this.selectedQuote.set(outcome.value);
    } else {
      this.detailError.set(outcome.error);
    }
  }
}
