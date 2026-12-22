import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { makeQuote } from '../../../../testing/quotes';
import { Quote } from '../models/quote';
import { QuoteSignalForm, trimmedTextError } from './quote-signal-form';

describe('trimmedTextError (mirrors backend Quote.Validate)', () => {
  it('rejects empty and whitespace-only values as required', () => {
    expect(trimmedTextError('', 'Author', 5)?.kind).toBe('required');
    expect(trimmedTextError('   ', 'Author', 5)).toEqual({ kind: 'required', message: 'Author is required.' });
  });

  it('measures length after trimming, like the backend', () => {
    expect(trimmedTextError('  abcde  ', 'Text', 5)).toBeUndefined();
    expect(trimmedTextError('abcdef', 'Text', 5)).toEqual({
      kind: 'maxLength',
      message: 'Text must be at most 5 characters.',
    });
  });

  // .NET string.Trim() and JavaScript String.prototype.trim() disagree on two characters
  // (checked by running both): U+0085 is whitespace only for .NET, U+FEFF only for JavaScript.
  // The real backend answers 400 "Author must not be null, empty, or whitespace." for "\u0085".
  it('treats U+0085 (NEL) as whitespace, like the backend', () => {
    expect(trimmedTextError('\u0085', 'Author', 5)?.kind).toBe('required');
    expect(trimmedTextError('\u0085abcde\u0085', 'Author', 5)).toBeUndefined();
  });

  it('does not treat U+FEFF as whitespace, like the backend', () => {
    expect(trimmedTextError('\uFEFF', 'Author', 5)).toBeUndefined();
  });
});

describe('QuoteSignalForm', () => {
  let fixture: ComponentFixture<QuoteSignalForm>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;
  let created: Quote[];

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [QuoteSignalForm],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteSignalForm);
    el = fixture.nativeElement;
    created = [];
    fixture.componentInstance.created.subscribe((q) => created.push(q));
    await fixture.whenStable();
  });

  afterEach(() => httpMock.verify());

  /** submit() is promise-based: let the action's awaits resolve, then render. */
  async function settle(): Promise<void> {
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();
  }

  const author = () => el.querySelector('#signal-author') as HTMLInputElement;
  const text = () => el.querySelector('#signal-text') as HTMLTextAreaElement;
  const submitButton = () => el.querySelector('button[type="submit"]') as HTMLButtonElement;
  const content = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';
  const formState = () => content('[data-testid="form-state"]').replace(/\s+/g, ' ');

  async function type(field: HTMLInputElement | HTMLTextAreaElement, value: string): Promise<void> {
    field.value = value;
    field.dispatchEvent(new Event('input'));
    await fixture.whenStable();
  }

  async function blur(field: HTMLElement): Promise<void> {
    field.dispatchEvent(new Event('focus'));
    field.dispatchEvent(new Event('blur'));
    await fixture.whenStable();
  }

  async function submit(): Promise<void> {
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit', { cancelable: true }));
    await settle();
  }

  async function fillValid(a = 'Tejal', t = 'Learning Angular Signal Forms.'): Promise<void> {
    await type(author(), a);
    await type(text(), t);
  }

  describe('form states', () => {
    it('starts pristine, untouched and invalid, with no errors shown', () => {
      expect(formState()).toBe('Form state: pristine · untouched · invalid');
      expect(el.querySelector('[data-testid="author-error"]')).toBeNull();
      expect(el.querySelector('[data-testid="text-error"]')).toBeNull();
      expect(author().hasAttribute('aria-invalid')).toBe(false);
    });

    it('becomes dirty after an input changes, without showing an error yet', async () => {
      await type(author(), 'Ada');
      expect(formState()).toBe('Form state: dirty · untouched · invalid');
      expect(el.querySelector('[data-testid="text-error"]')).toBeNull();
    });

    it('becomes touched when a field is left, and only then shows that field’s error', async () => {
      await blur(author());
      expect(formState()).toBe('Form state: pristine · touched · invalid');
      expect(content('[data-testid="author-error"]')).toBe('Author is required.');
      expect(el.querySelector('[data-testid="text-error"]')).toBeNull();
    });

    it('is valid when both fields satisfy the contract', async () => {
      await fillValid();
      expect(formState()).toBe('Form state: dirty · untouched · valid');
    });
  });

  describe('validation', () => {
    it.each([
      ['empty author', '', 'Some text', 'author', 'Author is required.'],
      ['empty text', 'Ada', '', 'text', 'Text is required.'],
      ['whitespace-only author', '   ', 'Some text', 'author', 'Author is required.'],
      ['whitespace-only text', 'Ada', ' \n\t ', 'text', 'Text is required.'],
      ['author over 200', 'a'.repeat(201), 'Some text', 'author', 'Author must be at most 200 characters.'],
      ['text over 1000', 'Ada', 't'.repeat(1001), 'text', 'Text must be at most 1000 characters.'],
    ])('rejects %s on submit and sends nothing', async (_case, a, t, field, message) => {
      await type(author(), a);
      await type(text(), t);
      await submit();

      expect(content(`[data-testid="${field}-error"]`)).toBe(message);
      const input = field === 'author' ? author() : text();
      expect(input.getAttribute('aria-invalid')).toBe('true');
      expect(input.getAttribute('aria-describedby')).toBe(`signal-${field}-error signal-${field}-hint`);
      httpMock.expectNone('/api/quotes');
    });

    it('blocks an author of only U+0085 and trims U+0085 from the posted values, like the backend', async () => {
      await fillValid('\u0085', 'Some text');
      await submit();
      expect(content('[data-testid="author-error"]')).toBe('Author is required.');
      httpMock.expectNone('/api/quotes');

      await type(author(), '\u0085Tejal\u0085');
      await submit();
      const req = httpMock.expectOne('/api/quotes');
      expect(req.request.body).toEqual({ author: 'Tejal', text: 'Some text' });
      req.flush(makeQuote(1, { author: 'Tejal' }), { status: 201, statusText: 'Created' });
      await settle();
    });

    it('accepts exactly 200 / 1000 characters after trimming surrounding spaces', async () => {
      await fillValid(`  ${'a'.repeat(200)}  `, ` ${'t'.repeat(1000)} `);
      expect(formState()).toContain('valid');
      expect(formState()).not.toContain('invalid');
    });

    it('shows both required errors on an empty submit and focuses the first invalid field', async () => {
      await submit();

      expect(content('[data-testid="author-error"]')).toBe('Author is required.');
      expect(content('[data-testid="text-error"]')).toBe('Text is required.');
      expect(formState()).toContain('touched');
      expect(document.activeElement).toBe(author());
      expect(content('[role="alert"]')).toBe('');
      expect(content('[role="status"]')).toBe('');
    });

    it('removes the error once the field is fixed', async () => {
      await submit();
      await type(author(), 'Ada');
      expect(el.querySelector('[data-testid="author-error"]')).toBeNull();
      expect(author().hasAttribute('aria-invalid')).toBe(false);
    });
  });

  describe('submission', () => {
    it('POSTs exactly { author, text } (trimmed) to /api/quotes and handles 201', async () => {
      await fillValid('  Tejal ', ' Learning Angular Signal Forms. ');
      await submit();

      const req = httpMock.expectOne('/api/quotes');
      expect(req.request.method).toBe('POST');
      expect(Object.keys(req.request.body).sort()).toEqual(['author', 'text']);
      expect(req.request.body).toEqual({ author: 'Tejal', text: 'Learning Angular Signal Forms.' });

      req.flush(makeQuote(1, { author: 'Tejal', text: 'Learning Angular Signal Forms.' }), {
        status: 201,
        statusText: 'Created',
      });
      await settle();

      expect(created.map((q) => q.author)).toEqual(['Tejal']);
      expect(content('[role="status"]')).toBe('Quote by Tejal added.');
      expect(content('[role="alert"]')).toBe('');
      expect(author().value).toBe('');
      expect(text().value).toBe('');
      expect(formState()).toBe('Form state: pristine · untouched · invalid');
      expect(el.querySelector('[data-testid="author-error"]')).toBeNull();
    });

    it('shows a loading state and ignores duplicate submits while the POST is in flight', async () => {
      await fillValid();
      await submit();
      expect(submitButton().disabled).toBe(true);
      expect(submitButton().textContent).toContain('Saving');
      expect(content('[role="status"]')).toBe('Submitting quote…');

      await submit();
      await submit();

      const req = httpMock.expectOne('/api/quotes'); // exactly one request
      req.flush(makeQuote(1), { status: 201, statusText: 'Created' });
      await settle();
      expect(submitButton().disabled).toBe(false);
      expect(created.length).toBe(1);
    });

    it('shows a server error, keeps the values and reports no success (500)', async () => {
      await fillValid();
      await submit();
      httpMock
        .expectOne('/api/quotes')
        .flush(
          { title: 'An unexpected error occurred.', detail: 'The server could not process your request.' },
          { status: 500, statusText: 'Server Error' },
        );
      await settle();

      expect(content('[role="alert"]')).toBe('The server could not process your request.');
      expect(content('[role="status"]')).toBe('');
      expect(created).toEqual([]);
      expect(author().value).toBe('Tejal');
      expect(submitButton().disabled).toBe(false);
    });

    it('explains that the API is unreachable (status 0) without a success message', async () => {
      await fillValid();
      await submit();
      httpMock.expectOne('/api/quotes').error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
      await settle();

      expect(content('[role="alert"]')).toContain('Cannot reach the server');
      expect(content('[role="status"]')).toBe('');
      expect(created).toEqual([]);
    });

    it.each([
      [401, 'Please log in before adding a quote.'],
      [403, 'Your account does not have the quotes.write permission.'],
    ])('explains HTTP %i', async (status, message) => {
      await fillValid();
      await submit();
      httpMock.expectOne('/api/quotes').flush(null, { status, statusText: 'x' });
      await settle();

      expect(content('[role="alert"]')).toBe(message);
      expect(created).toEqual([]);
    });

    it('shows a 400 field error from the server on that field, focuses it, and clears it on edit', async () => {
      await fillValid();
      await submit();
      httpMock
        .expectOne('/api/quotes')
        .flush(
          { title: 'One or more validation errors occurred.', errors: { Text: ['Text must contain no more than 1000 characters.'] } },
          { status: 400, statusText: 'Bad Request' },
        );
      await settle();

      expect(content('[data-testid="text-error"]')).toBe('Text must contain no more than 1000 characters.');
      expect(content('[role="alert"]')).toBe('The server rejected the quote. Fix the highlighted fields.');
      expect(document.activeElement).toBe(text());

      await type(text(), 'Shorter text');
      expect(el.querySelector('[data-testid="text-error"]')).toBeNull();
    });

    it('shows a server field error immediately, with no blur: submit() marks fields touched before the request', async () => {
      // Field state via the component's form (protected; bracket access is the test escape hatch).
      const textState = () => fixture.componentInstance['quoteForm'].text();

      await fillValid(); // input events only, never focus/blur
      expect(textState().touched()).toBe(false);

      await submit();
      // Signal Forms' submit() runs markAllAsTouched() before calling the action.
      expect(textState().touched()).toBe(true);
      expect(textState().invalid()).toBe(false);
      expect(el.querySelector('[data-testid="text-error"]')).toBeNull();

      httpMock
        .expectOne('/api/quotes')
        .flush({ errors: { Text: ['Text must contain no more than 1000 characters.'] } }, { status: 400, statusText: 'Bad Request' });
      await settle();

      // Attached as a submission error: invalid, and visible + accessible without any blur event.
      expect(textState().errors().map((e) => e.kind)).toEqual(['server']);
      expect(content('[data-testid="text-error"]')).toBe('Text must contain no more than 1000 characters.');
      expect(text().getAttribute('aria-invalid')).toBe('true');
      expect(text().getAttribute('aria-describedby')).toBe('signal-text-error signal-text-hint');
      expect(document.activeElement).toBe(text());
      // Author was valid and stays unmarked.
      expect(author().hasAttribute('aria-invalid')).toBe(false);
    });

    it('can be submitted again after a failure', async () => {
      await fillValid();
      await submit();
      httpMock.expectOne('/api/quotes').flush(null, { status: 403, statusText: 'Forbidden' });
      await settle();

      await submit();
      expect(content('[role="alert"]')).toBe('');
      httpMock.expectOne('/api/quotes').flush(makeQuote(1, { author: 'Tejal' }), { status: 201, statusText: 'Created' });
      await settle();
      expect(content('[role="status"]')).toBe('Quote by Tejal added.');
    });
  });
});
