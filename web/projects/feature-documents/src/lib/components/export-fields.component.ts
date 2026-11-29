import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  untracked,
} from '@angular/core';
import { FormField } from '@angular/forms/signals';
import { CatalogsStore } from '@impifact/core';
import {
  CardComponent,
  DatePickerComponent,
  FieldComponent,
  InputDirective,
  NonNegativeDirective,
  SelectComponent,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DOCUMENTS_I18N_SCOPE } from '../documents-i18n';
import {
  COLOMBIA_CODE,
  EXPORT_INCOTERMS,
  ExportModel,
  LOCAL_CURRENCY_CODE,
  applyExport,
  createExportForm,
  exportServerErrors,
} from '../forms/export.form';
import { variantFieldsOf } from '../forms/variant-fields';
import { VariantFieldsStore, emptyExportLine, withLineCount } from '../forms/variant-models';
import { VariantFieldState, variantFieldMessage } from './variant-messages';

/** Fields with a required rule and the key of their own message. */
const REQUIRED_KEYS = {
  incoterm: 'incotermRequired',
  specialTerms: 'specialTermsRequired',
  lossRisk: 'lossRiskRequired',
  calculationRate: 'calculationRateRequired',
  rateDate: 'rateDateRequired',
} as const satisfies Partial<Record<keyof ExportModel, string>>;

type MessageField = keyof Omit<ExportModel, 'lines'>;

/**
 * «Exportación» card: the delivery terms (Incoterm, transport costs and risk), an optional foreign currency with its
 * exchange rate, an optional buyer address abroad and the brand and model of each line. The currencies and countries
 * come from the Api catalogs. The rules live in `export.form.ts`; the card attaches its form to the page while it is
 * shown.
 */
@Component({
  selector: 'feat-export-fields',
  imports: [
    FormField,
    TranslocoPipe,
    CardComponent,
    DatePickerComponent,
    FieldComponent,
    InputDirective,
    NonNegativeDirective,
    SelectComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let f = form;
    <ui-card [title]="'documents.issue.export.title' | transloco">
      <p class="variant__hint">{{ 'documents.issue.export.intro' | transloco }}</p>

      <fieldset class="variant__group">
        <legend class="variant__legend">{{ 'documents.issue.export.delivery' | transloco }}</legend>
        <div class="variant__grid">
          <ui-field
            class="variant__wide"
            [label]="'documents.issue.export.incoterm' | transloco"
            [help]="'documents.issue.export.help.incoterm' | transloco"
            [error]="message('incoterm')"
            required
          >
            <ui-select [options]="incoterms()" [formField]="f.incoterm" />
          </ui-field>
          <ui-field
            class="variant__wide"
            [label]="'documents.issue.export.specialTerms' | transloco"
            [help]="'documents.issue.export.help.specialTerms' | transloco"
            [error]="message('specialTerms')"
            required
          >
            <input
              uiInput
              type="text"
              autocomplete="off"
              [placeholder]="'documents.issue.export.specialTermsPlaceholder' | transloco"
              [formField]="f.specialTerms"
            />
          </ui-field>
          <ui-field
            class="variant__wide"
            [label]="'documents.issue.export.lossRisk' | transloco"
            [help]="'documents.issue.export.help.lossRisk' | transloco"
            [error]="message('lossRisk')"
            required
          >
            <input
              uiInput
              type="text"
              autocomplete="off"
              [placeholder]="'documents.issue.export.lossRiskPlaceholder' | transloco"
              [formField]="f.lossRisk"
            />
          </ui-field>
        </div>
      </fieldset>

      <fieldset class="variant__group">
        <legend class="variant__legend">{{ 'documents.issue.export.currency' | transloco }}</legend>
        <div class="variant__grid">
          <ui-field
            class="variant__wide"
            [label]="'documents.issue.export.currencyLabel' | transloco"
            [help]="'documents.issue.export.help.currency' | transloco"
            [error]="message('currencyId')"
          >
            <ui-select [options]="currencies()" filter [formField]="f.currencyId" />
          </ui-field>
          @if (f.currencyId().value() !== '') {
            <ui-field
              [label]="'documents.issue.export.calculationRate' | transloco"
              [help]="'documents.issue.export.help.calculationRate' | transloco"
              [error]="message('calculationRate')"
              required
            >
              <input
                uiInput
                uiNonNegative
                type="number"
                step="0.01"
                [placeholder]="'documents.issue.export.calculationRatePlaceholder' | transloco"
                [formField]="f.calculationRate"
              />
            </ui-field>
            <ui-field
              [label]="'documents.issue.export.rateDate' | transloco"
              [error]="message('rateDate')"
              required
            >
              <ui-date-picker
                [placeholder]="'documents.filters.datePlaceholder' | transloco"
                [formField]="f.rateDate"
              />
            </ui-field>
            <p class="variant__notice variant__wide">
              {{ 'documents.issue.export.currencyNotice' | transloco }}
            </p>
          }
        </div>
      </fieldset>

      <fieldset class="variant__group">
        <legend class="variant__legend">{{ 'documents.issue.export.buyer' | transloco }}</legend>
        <div class="variant__grid">
          <ui-field
            class="variant__wide"
            [label]="'documents.issue.export.country' | transloco"
            [help]="'documents.issue.export.help.country' | transloco"
            [error]="message('countryId')"
          >
            <ui-select [options]="countries()" filter [formField]="f.countryId" />
          </ui-field>
          @if (f.countryId().value() !== '') {
            <ui-field
              [label]="'documents.issue.export.cityName' | transloco"
              [error]="message('cityName')"
            >
              <input uiInput type="text" autocomplete="off" [formField]="f.cityName" />
            </ui-field>
            <ui-field
              [label]="'documents.issue.export.stateName' | transloco"
              [error]="message('stateName')"
            >
              <input uiInput type="text" autocomplete="off" [formField]="f.stateName" />
            </ui-field>
          }
        </div>
      </fieldset>

      <fieldset class="variant__group">
        <legend class="variant__legend">{{ 'documents.issue.export.items' | transloco }}</legend>
        <p class="variant__hint">{{ 'documents.issue.export.itemsHint' | transloco }}</p>
        @for (name of lineNames(); track $index; let index = $index) {
          @if (f.lines[index]; as line) {
            <fieldset class="variant__line">
              <legend class="variant__legend">{{ lineTitle(index, name) }}</legend>
              <div class="variant__grid">
                <ui-field
                  [label]="'documents.issue.export.brand' | transloco"
                  [error]="lineMessage(line.brand())"
                >
                  <input uiInput type="text" autocomplete="off" [formField]="line.brand" />
                </ui-field>
                <ui-field
                  [label]="'documents.issue.export.model' | transloco"
                  [error]="lineMessage(line.modelName())"
                >
                  <input uiInput type="text" autocomplete="off" [formField]="line.modelName" />
                </ui-field>
              </div>
            </fieldset>
          }
        } @empty {
          <p class="variant__hint">{{ 'documents.issue.variant.noLines' | transloco }}</p>
        }
      </fieldset>
    </ui-card>
  `,
  styleUrl: './variant-fields.css',
})
export class ExportFieldsComponent {
  private readonly transloco = inject(TranslocoService);
  private readonly catalogs = inject(CatalogsStore);
  private readonly store = inject(VariantFieldsStore);

  /** Descriptions of the invoice lines, in order (the brand and model keep the same order). */
  readonly lineNames = input<readonly string[]>([]);

  protected readonly form = createExportForm(this.store.export);

  constructor() {
    // One brand and model entry per invoice line, also for the lines added before this card showed.
    effect(() => {
      const count = this.lineNames().length;
      untracked(() =>
        this.store.export.update((model) => withLineCount(model, count, emptyExportLine)),
      );
    });
    const detach = this.store.attach(
      variantFieldsOf(
        this.form,
        (body) => applyExport(body, this.store.export()),
        (errors) => exportServerErrors(this.form, errors),
      ),
    );
    inject(DestroyRef).onDestroy(detach);
  }

  private readonly currencyItems = this.catalogs.items('currencies');
  private readonly countryItems = this.catalogs.items('countries');

  protected readonly incoterms = computed(() =>
    EXPORT_INCOTERMS.map((id) => ({ id, name: this.text(`issue.export.incoterms.${id}`) })),
  );
  /** The company currency ('', no `idcurrency`) first, then every other currency of the catalog. */
  protected readonly currencies = computed(() => [
    { id: '', name: this.text('issue.export.localCurrency') },
    ...this.currencyItems()
      .filter((item) => item.code !== LOCAL_CURRENCY_CODE)
      .map((item) => ({ id: String(item.id), name: `${item.name} (${item.code})` })),
  ]);
  /** The customer's saved address ('') first, then every country but Colombia. */
  protected readonly countries = computed(() => [
    { id: '', name: this.text('issue.export.savedAddress') },
    ...this.countryItems()
      .filter((item) => item.code !== COLOMBIA_CODE)
      .map((item) => ({ id: String(item.id), name: item.name })),
  ]);

  protected lineTitle(index: number, name: string): string {
    const number = String(index + 1);
    const description = name.trim();
    return description
      ? this.text('issue.variant.lineTitle', { number, description })
      : this.text('issue.variant.lineTitleEmpty', { number });
  }

  protected message(name: MessageField): string | null {
    const state: VariantFieldState = this.form[name]();
    return variantFieldMessage(
      state,
      (key, params) => this.text(`issue.variantErrors.${key}`, params),
      (REQUIRED_KEYS as Partial<Record<MessageField, string>>)[name],
    );
  }

  protected lineMessage(state: VariantFieldState): string | null {
    return variantFieldMessage(state, (key, params) =>
      this.text(`issue.variantErrors.${key}`, params),
    );
  }

  private text(key: string, params?: Record<string, string>): string {
    return this.transloco.translate(`${DOCUMENTS_I18N_SCOPE}.${key}`, params);
  }
}
