import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  effect,
  inject,
  input,
  untracked,
} from '@angular/core';
import { FieldTree, FormField } from '@angular/forms/signals';
import { catalogSearch } from '@impifact/core';
import {
  CardComponent,
  CheckboxComponent,
  ComboboxComponent,
  ComboboxLabels,
  DigitsOnlyDirective,
  FieldComponent,
  InputDirective,
  NonNegativeDirective,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DOCUMENTS_I18N_SCOPE } from '../documents-i18n';
import {
  applyTransport,
  createTransportForm,
  transportServerErrors,
} from '../forms/transport.form';
import { variantFieldsOf } from '../forms/variant-fields';
import {
  TransportLineModel,
  VariantFieldsStore,
  emptyTransportLine,
  withLineCount,
} from '../forms/variant-models';
import { VariantFieldState, variantFieldMessage } from './variant-messages';

/** Fields with a required rule and the key of their own message. */
const REQUIRED_KEYS = {
  consignmentNumber: 'consignmentNumberRequired',
  internalNumber: 'internalNumberRequired',
  value: 'consignmentValueRequired',
  unitMeasureId: 'consignmentUnitRequired',
  quantity: 'consignmentQuantityRequired',
} as const satisfies Partial<Record<keyof TransportLineModel, string>>;

type CheckedField = keyof typeof REQUIRED_KEYS;

function translate(transloco: TranslocoService, key: string, params?: Record<string, string>) {
  return transloco.translate(`${DOCUMENTS_I18N_SCOPE}.${key}`, params);
}

/**
 * The consignment data of one line: whether it is an RNDC consignment and, if so, its numbers, value, unit and
 * quantity. Each line searches the `unit-measures` catalog on its own (`catalogSearch`).
 */
@Component({
  selector: 'feat-consignment-fields',
  imports: [
    FormField,
    TranslocoPipe,
    CheckboxComponent,
    ComboboxComponent,
    DigitsOnlyDirective,
    FieldComponent,
    InputDirective,
    NonNegativeDirective,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let l = line();
    <fieldset class="variant__line">
      <legend class="variant__legend">{{ title() }}</legend>
      <ui-checkbox
        class="variant__check"
        [formField]="l.rndc"
        [label]="'documents.issue.transport.rndc' | transloco"
      />
      @if (l.rndc().value()) {
        <div class="variant__grid">
          <ui-field
            [label]="'documents.issue.transport.consignmentNumber' | transloco"
            [help]="'documents.issue.transport.help.consignmentNumber' | transloco"
            [error]="message('consignmentNumber')"
            required
          >
            <input
              uiInput
              uiDigitsOnly
              type="text"
              autocomplete="off"
              [formField]="l.consignmentNumber"
            />
          </ui-field>
          <ui-field
            [label]="'documents.issue.transport.internalNumber' | transloco"
            [help]="'documents.issue.transport.help.internalNumber' | transloco"
            [error]="message('internalNumber')"
            required
          >
            <input uiInput type="text" autocomplete="off" [formField]="l.internalNumber" />
          </ui-field>
          <ui-field
            [label]="'documents.issue.transport.value' | transloco"
            [help]="'documents.issue.transport.help.value' | transloco"
            [error]="message('value')"
            required
          >
            <input uiInput uiNonNegative type="number" step="1" [formField]="l.value" />
          </ui-field>
          <ui-field
            [label]="'documents.issue.transport.unit' | transloco"
            [help]="'documents.issue.transport.help.unit' | transloco"
            [error]="message('unitMeasureId')"
            required
          >
            <ui-combobox
              [formField]="l.unitMeasureId"
              [options]="units.options()"
              [status]="units.state().status"
              [hasMore]="units.hasMore()"
              [labels]="unitLabels"
              (termChange)="units.search($event)"
              (loadMore)="units.loadMore()"
              (retry)="units.retry()"
            />
          </ui-field>
          <ui-field
            [label]="'documents.issue.transport.quantity' | transloco"
            [help]="'documents.issue.transport.help.quantity' | transloco"
            [error]="message('quantity')"
            required
          >
            <input uiInput uiNonNegative type="number" step="any" [formField]="l.quantity" />
          </ui-field>
        </div>
      }
    </fieldset>
  `,
  styleUrl: './variant-fields.css',
})
export class ConsignmentFieldsComponent {
  private readonly transloco = inject(TranslocoService);

  readonly line = input.required<FieldTree<TransportLineModel>>();
  /** Legend of the line («Línea 1: Flete Bogotá - Cali»). */
  readonly title = input.required<string>();

  protected readonly units = catalogSearch('unit-measures', {
    current: () => this.line().unitMeasureId().value(),
    otherName: (id) => this.text('issue.transport.otherUnit', { id: String(id) }),
  });
  protected readonly unitLabels: ComboboxLabels = {
    placeholder: this.text('issue.transport.unitPlaceholder'),
    loading: this.text('issue.transport.unitLoading'),
    error: this.text('issue.transport.unitError'),
    empty: this.text('issue.transport.unitNone'),
    retry: this.text('issue.transport.unitRetry'),
  };

  protected message(name: CheckedField): string | null {
    const state: VariantFieldState = this.line()[name]();
    return variantFieldMessage(
      state,
      (key, params) => this.text(`issue.variantErrors.${key}`, params),
      REQUIRED_KEYS[name],
    );
  }

  private text(key: string, params?: Record<string, string>): string {
    return translate(this.transloco, key, params);
  }
}

/**
 * «Transporte de carga» card: for each invoice line, whether it is a consignment of the RNDC (Registro Nacional de
 * Despachos de Carga) and its data. The rules live in `transport.form.ts`; the card attaches its form to the page while
 * it is shown.
 */
@Component({
  selector: 'feat-transport-fields',
  imports: [TranslocoPipe, CardComponent, ConsignmentFieldsComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-card [title]="'documents.issue.transport.title' | transloco">
      <p class="variant__hint">{{ 'documents.issue.transport.intro' | transloco }}</p>
      @for (name of lineNames(); track $index; let index = $index) {
        @if (form.lines[index]; as line) {
          <feat-consignment-fields [line]="line" [title]="lineTitle(index, name)" />
        }
      } @empty {
        <p class="variant__hint">{{ 'documents.issue.variant.noLines' | transloco }}</p>
      }
    </ui-card>
  `,
  styleUrl: './variant-fields.css',
})
export class TransportFieldsComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly store = inject(VariantFieldsStore);

  /** Descriptions of the invoice lines, in order (the transport data keeps the same order). */
  readonly lineNames = input<readonly string[]>([]);

  protected readonly form = createTransportForm(this.store.transport);

  constructor() {
    // One transport entry per invoice line, also for the lines added before this card showed.
    effect(() => {
      const count = this.lineNames().length;
      untracked(() =>
        this.store.transport.update((model) => withLineCount(model, count, emptyTransportLine)),
      );
    });
    const detach = this.store.attach(
      variantFieldsOf(
        this.form,
        (body) => applyTransport(body, this.store.transport()),
        (errors) => transportServerErrors(this.form, errors),
      ),
    );
    inject(DestroyRef).onDestroy(detach);
  }

  protected lineTitle(index: number, name: string): string {
    const number = String(index + 1);
    const description = name.trim();
    return description
      ? translate(this.transloco, 'issue.variant.lineTitle', { number, description })
      : translate(this.transloco, 'issue.variant.lineTitleEmpty', { number });
  }
}
