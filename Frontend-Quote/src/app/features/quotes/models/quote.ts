/**
 * Contracts of the Day3/Piece2 Quotes API (Models/Quote.cs, Endpoints/QuoteEndpoints.cs),
 * serialized by System.Text.Json with camelCase property names.
 */

/** A quote as returned by GET /api/quotes and GET /api/quotes/{id}. CreatedBy is never sent. */
export interface Quote {
  /** GUID string (Week 1 used int ids; Day3/Piece2 uses Guid). */
  readonly id: string;
  readonly author: string;
  readonly text: string;
  readonly isDeleted: boolean;
  /**
   * UTC timestamp, or null for quotes created before it was tracked. The raw API value
   * may lack the 'Z' designator; QuoteApiService normalizes it (see normalizeQuote).
   */
  readonly createdAt: string | null;
  readonly tag: string | null;
  readonly category: string | null;
}

/** Envelope of GET /api/quotes?page=&size= */
export interface PagedQuotes {
  readonly page: number;
  readonly size: number;
  readonly totalCount: number;
  readonly totalPages: number;
  readonly items: readonly Quote[];
}

/** Body of POST /api/quotes */
export interface CreateQuoteRequest {
  readonly author: string;
  readonly text: string;
}

/** Limits enforced by the backend (Quote.Validate checks trimmed lengths; paging checks in the GET endpoint). */
export const QUOTE_RULES = {
  authorMaxLength: 200,
  textMaxLength: 1000,
  maxPageSize: 100,
} as const;
