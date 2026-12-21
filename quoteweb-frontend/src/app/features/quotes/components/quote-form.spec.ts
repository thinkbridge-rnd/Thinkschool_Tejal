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
});
