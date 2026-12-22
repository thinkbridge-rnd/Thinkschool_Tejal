import { ChangeDetectionStrategy, Component, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Quote } from '../models/quote';
import { QuoteForm } from './quote-form';
import { QuoteSignalForm } from './quote-signal-form';

export type CreateQuoteVariant = 'reactive' | 'signal';

/**
 * Standalone page for comparing the two Create Quote implementations.
 * `variant` comes from the route's data (withComponentInputBinding). The original QuoteForm is
 * used as-is; the visible notice mirrors QuoteList.onCreated and has no live-region role,
 * because each form announces its own success.
 */
@Component({
  selector: 'app-create-quote-page',
  imports: [RouterLink, QuoteForm, QuoteSignalForm],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="create-page">
      <p class="muted" data-testid="variant">
        @if (variant() === 'signal') {
          Signal Forms (preview API, <code>&#64;angular/forms/signals</code>)
        } @else {
          Reactive Forms (original implementation)
        }
      </p>

      @if (lastCreated(); as quote) {
        <p class="success" data-testid="notice">
          Added a quote by {{ quote.author }}.
          <a [routerLink]="['/quotes', quote.id]">View it</a>
        </p>
      }

      @if (variant() === 'signal') {
        <app-quote-signal-form (created)="lastCreated.set($event)" />
      } @else {
        <app-quote-form (created)="lastCreated.set($event)" />
      }
    </section>
  `,
})
export class CreateQuotePage {
  readonly variant = input<CreateQuoteVariant>('reactive');
  protected readonly lastCreated = signal<Quote | null>(null);
}
