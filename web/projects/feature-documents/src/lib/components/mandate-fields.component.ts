import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  untracked,
} from '@angular/core';
import { FormField } from '@angular/forms/signals';
import { nitCheckDigit } from '@impifact/core';
import { CardComponent, DigitsOnlyDirective, FieldComponent, InputDirective } from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DOCUMENTS_I18N_SCOPE } from '../documents-i18n';
import { applyMandate, createMandateForm, mandateServerErrors } from '../forms/mandate.form';
import { variantFieldsOf } from '../forms/variant-fields';
import { VariantFieldsStore, emptyMandateLine, withLineCount } from '../forms/variant-models';
import { VariantFieldState, variantFieldMessage } from './variant-messages';

/**
 * «Mandato» card: the NIT of the third party on whose behalf each line is sold, empty for the company's own sales. The
 * check digit is computed from the NIT and shown under it. The rules live in `mandate.form.ts`; the card attaches its
 * form to the page while it is shown.
 */
@Component({
  selector: 'feat-mandate-fields',
  imports: [
    FormField,
    TranslocoPipe,
    CardComponent,
    DigitsOnlyDirective,
    FieldComponent,
    InputDirective,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-card [title]="'documents.issue.mandate.title' | transloco">
      <p class="variant__hint">{{ 'documents.issue.mandate.intro' | transloco }}</p>
      @for (name of lineNames(); track $index; let index = $index) {
        @if (form.lines[index]; as line) {
          <fieldset class="variant__line">
            <legend class="variant__legend">{{ lineTitle(index, name) }}</legend>
            <ui-field
              [label]="'documents.issue.mandate.nit' | transloco"
              [help]="'documents.issue.mandate.help.nit' | transloco"
              [hint]="dvHint(line.nit().value())"
              [error]="message(line.nit())"
            >
              <input
                uiInput
                uiDigitsOnly
                type="text"
                autocomplete="off"
                [placeholder]="'documents.issue.mandate.nitPlaceholder' | transloco"
                [formField]="line.nit"
              />
            </ui-field>
          </fieldset>
        }
      } @empty {
        <p class="variant__hint">{{ 'documents.issue.variant.noLines' | transloco }}</p>
      }
    </ui-card>
  `,
  styleUrl: './variant-fields.css',
})
export class MandateFieldsComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly store = inject(VariantFieldsStore);

  /** Descriptions of the invoice lines, in order (the mandate data keeps the same order). */
  readonly lineNames = input<readonly string[]>([]);

  protected readonly form = createMandateForm(this.store.mandate);

  constructor() {
    // One mandator entry per invoice line, also for the lines added before this card showed.
    effect(() => {
      const count = this.lineNames().length;
      untracked(() =>
        this.store.mandate.update((model) => withLineCount(model, count, emptyMandateLine)),
      );
    });
    const detach = this.store.attach(
      variantFieldsOf(
        this.form,
        (body) => applyMandate(body, this.store.mandate()),
        (errors) => mandateServerErrors(this.form, errors),
      ),
    );
    inject(DestroyRef).onDestroy(detach);
  }

  protected lineTitle(index: number, name: string): string {
    const number = String(index + 1);
    const description = name.trim();
    return description
      ? this.text('issue.variant.lineTitle', { number, description })
      : this.text('issue.variant.lineTitleEmpty', { number });
  }

  /** The check digit the invoice will carry, once the NIT has digits. */
  protected dvHint(nit: string): string {
    const dv = nitCheckDigit(nit.trim());
    return dv === null
      ? this.text('issue.mandate.nitHint')
      : this.text('issue.mandate.dvHint', { dv });
  }

  protected message(state: VariantFieldState): string | null {
    return variantFieldMessage(state, (key, params) =>
      this.text(`issue.variantErrors.${key}`, params),
    );
  }

  private text(key: string, params?: Record<string, string>): string {
    return this.transloco.translate(`${DOCUMENTS_I18N_SCOPE}.${key}`, params);
  }
}
