import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  inject,
  input,
  output,
} from '@angular/core';
import { FormField } from '@angular/forms/signals';
import { ButtonComponent, CardComponent, FieldComponent, InputDirective } from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DOCUMENTS_I18N_SCOPE } from '../documents-i18n';
import {
  aiuLines,
  aiuServerErrors,
  applyAiu,
  createAiuForm,
  hasAdministrationLine,
} from '../forms/aiu.form';
import { InvoiceLineModel } from '../forms/invoice.form';
import { variantFieldsOf } from '../forms/variant-fields';
import { VariantFieldsStore } from '../forms/variant-models';
import { VariantFieldState, variantFieldMessage } from './variant-messages';

/**
 * «Factura AIU» card: the object of the contract (`noteAIU`) and a shortcut that adds the administration, contingencies
 * and profit lines. It warns while no line is named «Administración», the one that carries the AIU note. The rules live
 * in `aiu.form.ts`; the card attaches its form to the page while it is shown.
 */
@Component({
  selector: 'feat-aiu-fields',
  imports: [
    FormField,
    TranslocoPipe,
    ButtonComponent,
    CardComponent,
    FieldComponent,
    InputDirective,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-card [title]="'documents.issue.aiu.title' | transloco">
      <p class="variant__hint">{{ 'documents.issue.aiu.intro' | transloco }}</p>
      <ui-field
        [label]="'documents.issue.aiu.note' | transloco"
        [help]="'documents.issue.aiu.help.note' | transloco"
        [error]="message(form.note(), 'aiuNoteRequired')"
        required
      >
        <textarea
          uiInput
          rows="2"
          [placeholder]="'documents.issue.aiu.notePlaceholder' | transloco"
          [formField]="form.note"
        ></textarea>
      </ui-field>
      @if (!hasAdministration()) {
        <p class="variant__notice" role="status">
          {{ 'documents.issue.aiu.noAdministration' | transloco }}
        </p>
      }
      <ui-button
        variant="secondary"
        size="small"
        [label]="'documents.issue.aiu.addLines' | transloco"
        (pressed)="addLines.emit(newLines())"
      />
    </ui-card>
  `,
  styleUrl: './variant-fields.css',
})
export class AiuFieldsComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly store = inject(VariantFieldsStore);

  /** Descriptions of the invoice lines, as typed. */
  readonly lineNames = input<readonly string[]>([]);
  /** The administration, contingencies and profit lines to add to the invoice. */
  readonly addLines = output<InvoiceLineModel[]>();

  protected readonly form = createAiuForm(this.store.aiu);
  protected readonly hasAdministration = computed(() =>
    hasAdministrationLine(this.lineNames().map((description) => ({ description }))),
  );

  constructor() {
    const detach = this.store.attach(
      variantFieldsOf(
        this.form,
        (body) => applyAiu(body, this.store.aiu()),
        (errors) => aiuServerErrors(this.form, errors),
      ),
    );
    inject(DestroyRef).onDestroy(detach);
  }

  protected newLines(): InvoiceLineModel[] {
    return aiuLines();
  }

  protected message(state: VariantFieldState, requiredKey: string): string | null {
    return variantFieldMessage(state, (key, params) => this.text(key, params), requiredKey);
  }

  private text(key: string, params?: Record<string, string>): string {
    return this.transloco.translate(`${DOCUMENTS_I18N_SCOPE}.issue.variantErrors.${key}`, params);
  }
}
