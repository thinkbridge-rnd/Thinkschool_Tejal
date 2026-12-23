import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { Subscription, finalize } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { ApiError, fieldErrorMessages, toApiError } from '../../../core/http/api-error';
import { QUOTE_RULES, Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';
import { QuoteForm } from './quote-form';

type LoadStatus = 'loading' | 'loaded' | 'error';

interface Notice {
  readonly kind: 'success' | 'error';
  readonly text: string;
  readonly quoteId?: string;
  /** True when another live region already announced it (QuoteForm announces its own success). */
  readonly silent?: boolean;
}

export const PAGE_SIZE_OPTIONS = [5, 10, 20, 50] as const;
export const PAGE_SIZE_STORAGE_KEY = 'angular-quotes.page-size';
const DEFAULT_PAGE_SIZE = 10;

@Component({
  selector: 'app-quote-list',
  imports: [DatePipe, RouterLink, QuoteForm],
  templateUrl: './quote-list.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class QuoteList {
  private readonly api = inject(QuoteApiService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly auth = inject(AuthService);

  // --- Server state (one page of quotes) ---
  protected readonly quotes = signal<readonly Quote[]>([]);
  protected readonly totalCount = signal(0);
  protected readonly totalPages = signal(0);
  protected readonly status = signal<LoadStatus>('loading');
  protected readonly loadError = signal<ApiError | null>(null);
  /** Field messages of a 400 ValidationProblem (e.g. "Size must be between 1 and 100."). */
  protected readonly loadFieldErrors = computed(() => fieldErrorMessages(this.loadError()));

  // --- Pagination state ---
  protected readonly page = signal(1);
  protected readonly pageSize = signal(readStoredPageSize());
  protected readonly pageSizeOptions = PAGE_SIZE_OPTIONS;

  // --- Client-side filter: an independent signal, combined with `quotes` below ---
  protected readonly searchTerm = signal('');

  // --- Delete state ---
  protected readonly confirmingDeleteId = signal<string | null>(null);
  protected readonly deletingId = signal<string | null>(null);
  protected readonly notice = signal<Notice | null>(null);

  // --- Derived state ---
  /** Derived from two independent signals: `quotes` (server) and `searchTerm` (user input). */
  protected readonly visibleQuotes = computed(() => {
    const term = this.searchTerm().trim().toLowerCase();
    const quotes = this.quotes();
    if (!term) {
      return quotes;
    }
    return quotes.filter(
      (quote) => quote.author.toLowerCase().includes(term) || quote.text.toLowerCase().includes(term),
    );
  });
  protected readonly hasPrevious = computed(() => this.page() > 1);
  protected readonly hasNext = computed(() => this.page() < this.totalPages());
  protected readonly pageInfo = computed(() =>
    this.totalPages() === 0 ? 'No pages' : `Page ${this.page()} of ${this.totalPages()}`,
  );
  protected readonly rangeInfo = computed(() => {
    const count = this.quotes().length;
    if (count === 0) {
      return `0 of ${this.totalCount()} quotes`;
    }
    const first = (this.page() - 1) * this.pageSize() + 1;
    return `Showing ${first}–${first + count - 1} of ${this.totalCount()} quotes`;
  });

  private loadSubscription?: Subscription;

  constructor() {
    // Legitimate side effect: keep the user's page-size preference across reloads.
    // (Derived values use computed(); effect() only talks to the outside world.)
    effect(() => {
      try {
        localStorage.setItem(PAGE_SIZE_STORAGE_KEY, String(this.pageSize()));
      } catch {
        // Storage can be unavailable (private mode, quota); the preference is optional.
      }
    });

    this.load();
  }

  protected load(): void {
    // Cancel an in-flight request so a slow, older page can never overwrite a newer one.
    this.loadSubscription?.unsubscribe();
    this.status.set('loading');
    this.loadError.set(null);

    this.loadSubscription = this.api
      .getPage(this.page(), this.pageSize())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          // The requested page no longer exists (e.g. its last quote was deleted): show the last
          // real page, or page 1 when nothing is left at all.
          const lastPage = Math.max(result.totalPages, 1);
          if (result.items.length === 0 && this.page() > lastPage) {
            this.page.set(lastPage);
            this.load();
            return;
          }
          this.quotes.set(result.items);
          this.totalCount.set(result.totalCount);
          this.totalPages.set(result.totalPages);
          this.status.set('loaded');
        },
        error: (err: unknown) => {
          this.loadError.set(toApiError(err));
          this.status.set('error');
        },
      });
  }

  protected goToPage(page: number): void {
    const target = Math.min(Math.max(page, 1), Math.max(this.totalPages(), 1));
    if (target === this.page() && this.status() === 'loaded') {
      return;
    }
    this.page.set(target);
    this.confirmingDeleteId.set(null);
    this.load();
  }

  protected changePageSize(value: string): void {
    const size = Number(value);
    if (!Number.isInteger(size) || size < 1 || size > QUOTE_RULES.maxPageSize) {
      return;
    }
    this.pageSize.set(size);
    this.page.set(1);
    this.load();
  }

  protected updateSearch(value: string): void {
    this.searchTerm.set(value);
  }

  protected requestDelete(id: string): void {
    this.notice.set(null);
    this.confirmingDeleteId.set(id);
  }

  protected cancelDelete(): void {
    this.confirmingDeleteId.set(null);
  }

  protected confirmDelete(quote: Quote): void {
    if (this.deletingId() !== null) {
      return;
    }
    this.deletingId.set(quote.id);

    this.api
      .delete(quote.id)
      .pipe(
        finalize(() => {
          this.deletingId.set(null);
          this.confirmingDeleteId.set(null);
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => {
          this.notice.set({ kind: 'success', text: `Deleted the quote by ${quote.author}.` });
          this.load();
        },
        error: (err: unknown) => {
          const error = toApiError(err);
          this.notice.set({ kind: 'error', text: deleteFailureMessage(error) });
          if (error.status === 404) {
            this.load();
          }
        },
      });
  }

  protected onCreated(quote: Quote): void {
    // The API orders by GUID, so the new quote can land on any page: link to it directly.
    // Visible confirmation with a link; QuoteForm's status region already announced it.
    this.notice.set({ kind: 'success', text: `Added a quote by ${quote.author}.`, quoteId: quote.id, silent: true });
    this.load();
  }
}

function deleteFailureMessage(error: ApiError): string {
  switch (error.status) {
    case 401:
      return 'Log in to delete quotes.';
    case 403:
      return 'You can only delete quotes you created (admins can delete any quote).';
    case 404:
      return 'That quote no longer exists. The list has been refreshed.';
    default:
      return `Delete failed: ${error.message}`;
  }
}

function readStoredPageSize(): number {
  try {
    const stored = Number(localStorage.getItem(PAGE_SIZE_STORAGE_KEY));
    return (PAGE_SIZE_OPTIONS as readonly number[]).includes(stored) ? stored : DEFAULT_PAGE_SIZE;
  } catch {
    return DEFAULT_PAGE_SIZE;
  }
}
