import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, map } from 'rxjs';
import { API_BASE_URL } from '../../../core/http/api-base-url';
import { CreateQuoteRequest, Quote, PagedQuotes } from '../models/quote';

/** HTTP access to /api/quotes. Auth headers are added by authInterceptor. */
@Injectable({ providedIn: 'root' })
export class QuoteApiService {
  private readonly http = inject(HttpClient);
  private readonly quotesUrl = `${inject(API_BASE_URL)}/quotes`;

  getPage(page: number, size: number): Observable<PagedQuotes> {
    const params = new HttpParams().set('page', page).set('size', size);
    return this.http
      .get<PagedQuotes>(this.quotesUrl, { params })
      .pipe(map((result) => ({ ...result, items: result.items.map(normalizeQuote) })));
  }

  getById(id: string): Observable<Quote> {
    return this.http.get<Quote>(`${this.quotesUrl}/${encodeURIComponent(id)}`).pipe(map(normalizeQuote));
  }

  /** Requires the quotes.write permission. */
  create(request: CreateQuoteRequest): Observable<Quote> {
    return this.http.post<Quote>(this.quotesUrl, request).pipe(map(normalizeQuote));
  }

  /** Requires quotes.write and ownership of the quote (or quotes.admin). Soft delete on the server. */
  delete(id: string): Observable<void> {
    return this.http.delete<void>(`${this.quotesUrl}/${encodeURIComponent(id)}`);
  }
}

/**
 * The backend stores CreatedAt in UTC, but quotes read back from SQLite come out with
 * DateTimeKind.Unspecified and serialize without a 'Z' (e.g. "2026-08-03T13:15:35.42736"),
 * while a freshly created quote does carry the 'Z'. Without a designator, JavaScript and
 * DatePipe would read the value as local time, shifting it by the user's UTC offset.
 */
export function normalizeQuote(quote: Quote): Quote {
  const createdAt = quote.createdAt;
  if (createdAt && !/(Z|[+-]\d{2}:?\d{2})$/i.test(createdAt)) {
    return { ...quote, createdAt: `${createdAt}Z` };
  }
  return quote;
}
