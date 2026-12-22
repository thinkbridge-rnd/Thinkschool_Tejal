import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FormControl } from '@angular/forms';
import { makeQuote } from '../../../../testing/quotes';
import { Quote } from '../models/quote';
import { QuoteForm, trimmedText } from './quote-form';

describe('trimmedText validator (mirrors backend Quote.Validate)', () => {
  const validator = trimmedText(5);

  it('rejects empty and whitespace-only values', () => {
    expect(validator(new FormControl(''))).toEqual({ required: true });
    expect(validator(new FormControl('   '))).toEqual({ required: true });
  });

  it('measures length after trimming, like the backend', () => {
    expect(validator(new FormControl('  abcde  '))).toBeNull();
    expect(validator(new FormControl('abcdef'))).toEqual({ maxlength: { requiredLength: 5, actualLength: 6 } });
  });
});

describe('QuoteForm', () => {
  let fixture: ComponentFixture<QuoteForm>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;
  let created: Quote[];

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [QuoteForm],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteForm);
    el = fixture.nativeElement;
    created = [];
    fixture.componentInstance.created.subscribe((q) => created.push(q));
    await fixture.whenStable();
  });

  afterEach(() => httpMock.verify());

  async function type(selector: string, value: string): Promise<void> {
    const input = el.querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await fixture.whenStable();
  }

  const submitButton = () => el.querySelector('button[type="submit"]') as HTMLButtonElement;

  it('shows required errors and sends nothing for an empty or whitespace-only form', async () => {
    await type('#author', '   ');
    await submit();

    expect(el.querySelector('[data-testid="author-error"]')?.textContent).toContain('Author is required');
    expect(el.querySelector('[data-testid="text-error"]')?.textContent).toContain('Text is required');
    httpMock.expectNone('/api/quotes');
  });

  it('rejects an author longer than 200 characters', async () => {
    await type('#author', 'a'.repeat(201));
    await type('#text', 'ok');
    await submit();

    expect(el.querySelector('[data-testid="author-error"]')?.textContent).toContain('at most 200');
    httpMock.expectNone('/api/quotes');
  });

  it('POSTs trimmed values, emits the created quote and resets', async () => {
    await type('#author', '  Ada  ');
    await type('#text', ' Hello ');
    await submit();

    const req = httpMock.expectOne('/api/quotes');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ author: 'Ada', text: 'Hello' });
    req.flush(makeQuote(1, { author: 'Ada', text: 'Hello' }), { status: 201, statusText: 'Created' });
    await fixture.whenStable();

    expect(created.map((q) => q.author)).toEqual(['Ada']);
    expect((el.querySelector('#author') as HTMLInputElement).value).toBe('');
  });

  it('ignores duplicate submissions while a request is in flight', async () => {
    await type('#author', 'Ada');
    await type('#text', 'Hello');
    await submit();
    await submit();
    await submit();

    expect(submitButton().disabled).toBe(true);
    expect(submitButton().textContent).toContain('Saving');
    const req = httpMock.expectOne('/api/quotes'); // exactly one request
    req.flush(makeQuote(1), { status: 201, statusText: 'Created' });
    await fixture.whenStable();
    expect(submitButton().disabled).toBe(false);
  });

  it('shows backend validation errors on the matching field (PascalCase keys)', async () => {
    await type('#author', 'Ada');
    await type('#text', 'Hello');
    await submit();

    httpMock
      .expectOne('/api/quotes')
      .flush(
        { title: 'One or more validation errors occurred.', errors: { Text: ['Text must contain no more than 1000 characters.'] } },
        { status: 400, statusText: 'Bad Request' },
      );
    await fixture.whenStable();

    expect(el.querySelector('[data-testid="text-error"]')?.textContent).toContain('no more than 1000 characters');
    expect(el.querySelector('[role="alert"]')?.textContent).toContain('Fix the highlighted fields');
    expect(submitButton().disabled).toBe(false);
  });

  it.each([
    [401, 'Please log in'],
    [403, 'quotes.write permission'],
  ])('explains HTTP %i', async (status, message) => {
    await type('#author', 'Ada');
    await type('#text', 'Hello');
    await submit();
    httpMock.expectOne('/api/quotes').flush(null, { status, statusText: 'x' });
    await fixture.whenStable();

    expect(el.querySelector('[role="alert"]')?.textContent).toContain(message);
    expect(created).toEqual([]);
  });

  describe('accessibility', () => {
    const field = (id: 'author' | 'text') => el.querySelector(`#${id}`) as HTMLInputElement | HTMLTextAreaElement;
    const status = () => el.querySelector('[role="status"]') as HTMLElement;
    const alert = () => el.querySelector('[role="alert"]') as HTMLElement;

    /** Every id in aria-describedby must resolve, inside the form, to an element with text. */
    function describedByTexts(id: 'author' | 'text'): string[] {
      const ids = (field(id).getAttribute('aria-describedby') ?? '').split(/\s+/).filter(Boolean);
      return ids.map((ref) => {
        const target = el.querySelector(`#${ref}`);
        expect(target, `aria-describedby references missing #${ref}`).not.toBeNull();
        const text = target!.textContent!.trim();
        expect(text, `#${ref} is empty`).not.toBe('');
        return text;
      });
    }

    async function submitValidQuote(): Promise<void> {
      await type('#author', 'Ada');
      await type('#text', 'Hello');
      await submit();
    }

    it('keeps each field explicitly associated with its label', () => {
      for (const id of ['author', 'text'] as const) {
        const label = el.querySelector(`label[for="${id}"]`);
        expect(label?.textContent?.trim()).toBe(id === 'author' ? 'Author' : 'Text');
        expect(field(id).id).toBe(id);
      }
    });

    it('starts without aria-invalid and describes each field by its hint only', () => {
      expect(field('author').hasAttribute('aria-invalid')).toBe(false);
      expect(field('text').hasAttribute('aria-invalid')).toBe(false);
      expect(field('author').getAttribute('aria-describedby')).toBe('author-hint');
      expect(describedByTexts('author')).toEqual(['Required. Up to 200 characters.']);
      expect(describedByTexts('text')).toEqual(['Required. Up to 1000 characters.']);
    });

    it('sets aria-invalid and points aria-describedby at the shown error and the hint', async () => {
      await type('#text', 'ok');
      await submit();

      expect(field('author').getAttribute('aria-invalid')).toBe('true');
      expect(field('author').getAttribute('aria-describedby')).toBe('author-error author-hint');
      expect(describedByTexts('author')).toEqual(['Author is required.', 'Required. Up to 200 characters.']);

      // The valid field stays unmarked.
      expect(field('text').hasAttribute('aria-invalid')).toBe(false);
      expect(field('text').getAttribute('aria-describedby')).toBe('text-hint');
    });

    it('removes aria-invalid and the error reference once the field is fixed', async () => {
      await submit();
      expect(field('author').getAttribute('aria-invalid')).toBe('true');

      await type('#author', 'Ada');

      expect(field('author').hasAttribute('aria-invalid')).toBe(false);
      expect(field('author').getAttribute('aria-describedby')).toBe('author-hint');
      expect(el.querySelector('#author-error')).toBeNull();
    });

    it('focuses the first invalid field when client-side validation fails', async () => {
      await submit();
      expect(document.activeElement).toBe(field('author'));

      await type('#author', 'Ada');
      await submit();
      expect(document.activeElement).toBe(field('text'));
      httpMock.expectNone('/api/quotes');
    });

    it('focuses the field named in a server validation error', async () => {
      await submitValidQuote();
      (document.activeElement as HTMLElement | null)?.blur();

      httpMock
        .expectOne('/api/quotes')
        .flush(
          { title: 'One or more validation errors occurred.', errors: { Text: ['Text must contain no more than 1000 characters.'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await fixture.whenStable();

      expect(document.activeElement).toBe(field('text'));
      expect(field('text').getAttribute('aria-invalid')).toBe('true');
      expect(describedByTexts('text')[0]).toBe('Text must contain no more than 1000 characters.');
    });

    it('renders both live regions empty from the start', () => {
      expect(status()).not.toBeNull();
      expect(alert()).not.toBeNull();
      expect(status().textContent?.trim()).toBe('');
      expect(alert().textContent?.trim()).toBe('');
    });

    it('does not announce client-side validation failures (the focused field carries the error)', async () => {
      await submit();
      expect(status().textContent?.trim()).toBe('');
      expect(alert().textContent?.trim()).toBe('');
    });

    it('announces submitting, then success, in the status region only', async () => {
      await submitValidQuote();
      expect(status().textContent?.trim()).toBe('Submitting quote…');
      expect(alert().textContent?.trim()).toBe('');

      httpMock.expectOne('/api/quotes').flush(makeQuote(1, { author: 'Ada' }), { status: 201, statusText: 'Created' });
      await fixture.whenStable();

      expect(status().textContent?.trim()).toBe('Quote by Ada added.');
      expect(alert().textContent?.trim()).toBe('');
    });

    it('announces a server error in the alert region only, clearing the status region', async () => {
      await submitValidQuote();
      httpMock.expectOne('/api/quotes').flush(
        { title: 'An unexpected error occurred.', detail: 'The server could not process your request.' },
        { status: 500, statusText: 'Server Error' },
      );
      await fixture.whenStable();

      expect(alert().textContent?.trim()).toBe('The server could not process your request.');
      expect(status().textContent?.trim()).toBe('');
      // Live regions are announced, not focused: focus is not moved for non-field errors.
      expect(document.activeElement).not.toBe(field('author'));
    });

    it('clears a previous server error when the quote is submitted again', async () => {
      await submitValidQuote();
      httpMock.expectOne('/api/quotes').flush(null, { status: 403, statusText: 'Forbidden' });
      await fixture.whenStable();
      expect(alert().textContent).toContain('quotes.write permission');

      await submit();
      expect(alert().textContent?.trim()).toBe('');
      expect(status().textContent?.trim()).toBe('Submitting quote…');
      httpMock.expectOne('/api/quotes').flush(makeQuote(1), { status: 201, statusText: 'Created' });
      await fixture.whenStable();
    });

    it('announces submitting once even when submit is triggered repeatedly', async () => {
      await submitValidQuote();
      await submit();

      expect(status().textContent?.trim()).toBe('Submitting quote…');
      httpMock.expectOne('/api/quotes').flush(makeQuote(1), { status: 201, statusText: 'Created' });
      await fixture.whenStable();
    });
  });
});
