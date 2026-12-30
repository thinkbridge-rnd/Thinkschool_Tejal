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
  template: `
    <section class="create-page">
      <header class="page-header">
        <h2>Create a quote</h2>
        <p class="muted" data-testid="variant">
          @if (variant() === 'signal') {
            Built with Signal Forms (preview API, <code>&#64;angular/forms/signals</code>)
          } @else {
            Built with Reactive Forms (original implementation)
          }
        </p>
      </header>

      <nav class="form-switch" aria-label="Form version">
        <a routerLink="/create/reactive" routerLinkActive="active" ariaCurrentWhenActive="page">Reactive form</a>
        <a routerLink="/create/signal" routerLinkActive="active" ariaCurrentWhenActive="page">Signal form</a>
      </nav>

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
