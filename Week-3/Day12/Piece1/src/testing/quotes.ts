import { Quote, PagedQuotes } from '../app/features/quotes/models/quote';

/** Test data shaped exactly like the Day3/Piece2 JSON (camelCase, GUID ids). */
export function makeQuote(n: number, overrides: Partial<Quote> = {}): Quote {
  return {
    id: `00000000-0000-4000-8000-${String(n).padStart(12, '0')}`,
    author: `Author ${n}`,
    text: `Quote text ${n}`,
    isDeleted: false,
    createdAt: '2026-12-14T09:20:20Z',
    tag: null,
    category: null,
    ...overrides,
  };
}

export function makePage(page: number, size: number, totalCount: number, items?: Quote[]): PagedQuotes {
  const totalPages = Math.ceil(totalCount / size);
  const start = (page - 1) * size;
  const count = Math.max(0, Math.min(size, totalCount - start));
  return {
    page,
    size,
    totalCount,
    totalPages,
    items: items ?? Array.from({ length: count }, (_, i) => makeQuote(start + i + 1)),
  };
}
