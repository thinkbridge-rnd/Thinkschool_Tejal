import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { Quote } from '../models/quote';
import { QuoteForm } from './quote-form';
import { QuoteSignalForm } from './quote-signal-form';

export type CreateQuoteVariant = 'reactive' | 'signal';

/**
 * Standalone page for comparing the two Create Quote implementations.
 * `variant` comes from the route's data (withComponentInputBinding). The original QuoteForm is
 * used as-is; the visible notice links to the new quote and has no live-region role,
 * because each form announces its own success.
 */
@Component({
  selector: 'app-create-quote-page',
  imports: [RouterLink, RouterLinkActive, QuoteForm, QuoteSignalForm],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './create-quote-page.html',
})
export class CreateQuotePage {
  readonly variant = input<CreateQuoteVariant>('reactive');
  protected readonly lastCreated = signal<Quote | null>(null);
}
