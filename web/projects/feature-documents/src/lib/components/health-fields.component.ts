import { ChangeDetectionStrategy, Component, computed, inject, input } from '@angular/core';
import { FieldTree, FormField, ValidationError } from '@angular/forms/signals';
import {
  ButtonComponent,
  CardComponent,
  CheckboxComponent,
  DatePickerComponent,
  FieldComponent,
  InputDirective,
  NonNegativeDirective,
  SelectComponent,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { DOCUMENTS_I18N_SCOPE } from '../documents-i18n';
import {
  HEALTH_AGREEMENTS,
  HEALTH_CONTRIBUTION_CONCEPTS,
  HEALTH_COVERAGES,
  HEALTH_OPERATIONS,
  HEALTH_PAYMENT_METHODS,
  HEALTH_WITHOUT_CONTRACT,
  HealthModel,
  emptyPatient,
  sendsUsers,
  usersRule,
} from '../forms/health.form';

interface FieldState {
  touched(): boolean;
  errors(): readonly ValidationError[];
}

/** Fields with a required rule and the key of their own message. */
const REQUIRED_KEYS = {
  periodStart: 'periodStartRequired',
  periodEnd: 'periodEndRequired',
  operationId: 'operationRequired',
  providerCode: 'providerCodeRequired',
  paymentMethodId: 'paymentMethodRequired',
  coverageId: 'coverageRequired',
  contractNumber: 'contractNumberRequired',
  policyNumber: 'policyNumberRequired',
  contributionAmount: 'contributionAmountRequired',
  contributionDate: 'contributionDateRequired',
} as const satisfies Partial<Record<keyof HealthModel, string>>;

type CheckedField = keyof typeof REQUIRED_KEYS;

let nextId = 0;

/**
 * «Sector salud» card of the invoice: off by default; turned on, it asks for the billing period, the health operation
 * and, when the operation carries the health extension, the provider and coverage data shared by every user plus the
 * optional patients. The rules live in `health.form.ts`; this component only shows the fields and their messages
 * (client errors after the person leaves a field, and the Api's errors that `submit` places on them).
 */
@Component({
  selector: 'feat-health-fields',
  imports: [
    FormField,
    TranslocoPipe,
    ButtonComponent,
    CardComponent,
    CheckboxComponent,
    DatePickerComponent,
    FieldComponent,
    InputDirective,
    NonNegativeDirective,
    SelectComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @let h = health();
    <ui-card [title]="'documents.issue.health.title' | transloco">
      <ui-checkbox
        [formField]="h.enabled"
        [label]="'documents.issue.health.enabled' | transloco"
        [ariaDescribedBy]="hintId"
      />
      <p class="health__hint" [id]="hintId">
        {{ 'documents.issue.health.enabledHint' | transloco }}
      </p>

      @if (enabled()) {
        <div class="health__grid">
          <ui-field
            [label]="'documents.issue.health.periodStart' | transloco"
            [help]="'documents.issue.health.help.period' | transloco"
            [error]="errors().periodStart"
            required
          >
            <ui-date-picker
              [placeholder]="'documents.filters.datePlaceholder' | transloco"
              [formField]="h.periodStart"
            />
          </ui-field>
          <ui-field
            [label]="'documents.issue.health.periodEnd' | transloco"
            [help]="'documents.issue.health.help.period' | transloco"
            [error]="errors().periodEnd"
            required
          >
            <ui-date-picker
              [placeholder]="'documents.filters.datePlaceholder' | transloco"
              [formField]="h.periodEnd"
            />
          </ui-field>
          <ui-field
            class="health__wide"
            [label]="'documents.issue.health.operation' | transloco"
            [help]="'documents.issue.health.help.operation' | transloco"
            [error]="errors().operationId"
            required
          >
            <ui-select [options]="operations()" [formField]="h.operationId" />
          </ui-field>
        </div>

        @switch (rule()) {
          @case ('forbidden') {
            <p class="health__notice" role="status">
              {{ 'documents.issue.health.collectionNotice' | transloco }}
            </p>
          }
          @case ('optional') {
            <ui-checkbox
              class="health__check"
              [formField]="h.includeUsers"
              [label]="'documents.issue.health.includeUsers' | transloco"
            />
          }
        }

        @if (withUsers()) {
          <fieldset class="health__group">
            <legend class="health__legend">
              {{ 'documents.issue.health.collection' | transloco }}
            </legend>
            <p class="health__hint">{{ 'documents.issue.health.collectionHint' | transloco }}</p>
            <div class="health__grid">
              <ui-field
                [label]="'documents.issue.health.providerCode' | transloco"
                [help]="'documents.issue.health.help.providerCode' | transloco"
                [error]="errors().providerCode"
                required
              >
                <input
                  uiInput
                  type="text"
                  autocomplete="off"
                  [placeholder]="'documents.issue.health.providerCodePlaceholder' | transloco"
                  [formField]="h.providerCode"
                />
              </ui-field>
              <ui-field
                [label]="'documents.issue.health.paymentMethod' | transloco"
                [help]="'documents.issue.health.help.paymentMethod' | transloco"
                [error]="errors().paymentMethodId"
                required
              >
                <ui-select [options]="paymentMethods()" [formField]="h.paymentMethodId" />
              </ui-field>
              <ui-field
                class="health__wide"
                [label]="'documents.issue.health.coverage' | transloco"
                [help]="'documents.issue.health.help.coverage' | transloco"
                [error]="errors().coverageId"
                required
              >
                <ui-select [options]="coverages()" filter [formField]="h.coverageId" />
              </ui-field>
              <ui-field
                [label]="'documents.issue.health.agreement' | transloco"
                [help]="'documents.issue.health.help.agreement' | transloco"
                required
              >
                <ui-select [options]="agreements()" [formField]="h.agreement" />
              </ui-field>
              @switch (agreement()) {
                @case ('contract') {
                  <ui-field
                    [label]="'documents.issue.health.contractNumber' | transloco"
                    [help]="'documents.issue.health.help.contractNumber' | transloco"
                    [error]="errors().contractNumber"
                    required
                  >
                    <input uiInput type="text" autocomplete="off" [formField]="h.contractNumber" />
                  </ui-field>
                }
                @case ('policy') {
                  <ui-field
                    [label]="'documents.issue.health.policyNumber' | transloco"
                    [help]="'documents.issue.health.help.policyNumber' | transloco"
                    [error]="errors().policyNumber"
                    required
                  >
                    <input uiInput type="text" autocomplete="off" [formField]="h.policyNumber" />
                  </ui-field>
                }
              }
              @if (agreement() !== 'contract') {
                <ui-field
                  class="health__wide"
                  [label]="'documents.issue.health.withoutContract' | transloco"
                  [help]="'documents.issue.health.help.withoutContract' | transloco"
                  [error]="message(h.withoutContractId())"
                >
                  <ui-select [options]="withoutContract()" [formField]="h.withoutContractId" />
                </ui-field>
              }
            </div>
          </fieldset>

          <fieldset class="health__group">
            <legend class="health__legend">
              {{ 'documents.issue.health.patients' | transloco }}
            </legend>
            <p class="health__hint">{{ 'documents.issue.health.help.patients' | transloco }}</p>
            @for (patient of h.patients().value(); track $index; let index = $index) {
              @let fields = patientFields(index);
              <fieldset class="health__patient">
                <legend class="health__legend">
                  {{ 'documents.issue.health.patient' | transloco: { number: index + 1 } }}
                </legend>
                <div class="health__grid">
                  <ui-field
                    [label]="'documents.issue.health.identificationNumber' | transloco"
                    [error]="message(fields.identificationNumber())"
                  >
                    <input
                      uiInput
                      type="text"
                      autocomplete="off"
                      [formField]="fields.identificationNumber"
                    />
                  </ui-field>
                  <ui-field
                    [label]="'documents.issue.health.firstName' | transloco"
                    [error]="message(fields.firstName())"
                  >
                    <input uiInput type="text" autocomplete="off" [formField]="fields.firstName" />
                  </ui-field>
                  <ui-field
                    [label]="'documents.issue.health.surname' | transloco"
                    [error]="message(fields.surname())"
                  >
                    <input uiInput type="text" autocomplete="off" [formField]="fields.surname" />
                  </ui-field>
                </div>
                <ui-button
                  variant="ghost"
                  size="small"
                  [label]="
                    'documents.issue.health.removePatient' | transloco: { number: index + 1 }
                  "
                  (pressed)="removePatient(index)"
                />
              </fieldset>
            } @empty {
              <p class="health__hint">{{ 'documents.issue.health.patientsEmpty' | transloco }}</p>
            }
            <ui-button
              variant="secondary"
              size="small"
              [label]="'documents.issue.health.addPatient' | transloco"
              (pressed)="addPatient()"
            />
          </fieldset>
        }

        <fieldset class="health__group">
          <legend class="health__legend">
            {{ 'documents.issue.health.contribution' | transloco }}
          </legend>
          <p class="health__hint">{{ 'documents.issue.health.contributionHint' | transloco }}</p>
          <div class="health__grid">
            <ui-field
              class="health__wide"
              [label]="'documents.issue.health.contributionConcept' | transloco"
              [help]="'documents.issue.health.help.contributionConcept' | transloco"
              [error]="message(h.contributionConceptId())"
            >
              <ui-select [options]="contributionConcepts()" [formField]="h.contributionConceptId" />
            </ui-field>
            @if (value().contributionConceptId !== '') {
              <ui-field
                [label]="'documents.issue.health.contributionAmount' | transloco"
                [help]="'documents.issue.health.help.contributionAmount' | transloco"
                [error]="errors().contributionAmount"
                required
              >
                <input
                  uiInput
                  uiNonNegative
                  type="number"
                  step="0.01"
                  [placeholder]="'documents.issue.health.contributionAmountPlaceholder' | transloco"
                  [formField]="h.contributionAmount"
                />
              </ui-field>
              <ui-field
                [label]="'documents.issue.health.contributionDate' | transloco"
                [error]="errors().contributionDate"
                required
              >
                <ui-date-picker
                  [placeholder]="'documents.filters.datePlaceholder' | transloco"
                  [formField]="h.contributionDate"
                />
              </ui-field>
            }
          </div>
        </fieldset>
      }
    </ui-card>
  `,
  styles: `
    :host {
      display: block;
    }
    .health__hint,
    .health__notice {
      margin: var(--if-space-1) 0 var(--if-space-3);
      font-size: var(--if-font-size-sm);
      color: var(--if-color-text-muted);
    }
    .health__notice {
      color: var(--if-color-text);
    }
    .health__check {
      display: block;
      margin-block-end: var(--if-space-3);
    }
    .health__grid {
      display: grid;
      gap: 0 var(--if-space-3);
      grid-template-columns: repeat(auto-fill, minmax(min(100%, 12rem), 1fr));
    }
    .health__wide {
      grid-column: 1 / -1;
    }
    .health__group,
    .health__patient {
      min-inline-size: 0;
      margin: 0 0 var(--if-space-3);
      padding: var(--if-space-3);
      border: 1px solid var(--if-color-border);
      border-radius: var(--if-radius-md);
    }
    .health__patient {
      background: var(--if-color-bg);
    }
    .health__legend {
      padding: 0 var(--if-space-1);
      font-size: var(--if-font-size-sm);
      font-weight: var(--if-font-weight-bold);
    }
  `,
})
export class HealthFieldsComponent {
  private readonly transloco = inject(TranslocoService);

  readonly health = input.required<FieldTree<HealthModel>>();

  protected readonly hintId = `health-hint-${nextId++}`;

  protected readonly value = computed(() => this.health()().value());
  protected readonly enabled = computed(() => this.value().enabled);
  protected readonly rule = computed(() => usersRule(this.value().operationId));
  protected readonly withUsers = computed(() => sendsUsers(this.value()));
  protected readonly agreement = computed(() => this.value().agreement);

  protected readonly operations = computed(() => this.options(HEALTH_OPERATIONS, 'operations'));
  protected readonly paymentMethods = computed(() =>
    this.options(HEALTH_PAYMENT_METHODS, 'paymentMethods'),
  );
  protected readonly coverages = computed(() => this.options(HEALTH_COVERAGES, 'coverages'));
  protected readonly agreements = computed(() => this.options(HEALTH_AGREEMENTS, 'agreements'));
  protected readonly withoutContract = computed(() => [
    { id: '', name: this.text('withoutContractNone') },
    ...this.options(HEALTH_WITHOUT_CONTRACT, 'withoutContractReasons'),
  ]);
  protected readonly contributionConcepts = computed(() => [
    { id: '', name: this.text('contributionNone') },
    ...this.options(HEALTH_CONTRIBUTION_CONCEPTS, 'contributionConcepts'),
  ]);

  /** Message under each field with a required rule, only after the person left it or tried to issue. */
  protected readonly errors = computed(() => {
    const tree = this.health();
    const entries = (Object.keys(REQUIRED_KEYS) as CheckedField[]).map((name) => [
      name,
      this.message(tree[name](), REQUIRED_KEYS[name]),
    ]);
    return Object.fromEntries(entries) as Record<CheckedField, string | null>;
  });

  /** Fields of the patient `index` (always there: the template walks the model's patients). */
  protected patientFields(index: number) {
    return this.health().patients[index] as NonNullable<
      ReturnType<typeof this.health>['patients'][number]
    >;
  }

  protected addPatient(): void {
    this.health()
      .patients()
      .value.update((patients) => [...patients, emptyPatient()]);
  }

  protected removePatient(index: number): void {
    this.health()
      .patients()
      .value.update((patients) => patients.filter((_, i) => i !== index));
  }

  /** First error of a field as text: the Api's own message, or the feature text of a client rule. */
  protected message(state: FieldState, requiredKey?: string): string | null {
    const error = state.touched() ? state.errors()[0] : undefined;
    if (!error) return null;
    switch (error.kind) {
      case 'required':
        return requiredKey ? this.text(`errors.${requiredKey}`) : null;
      case 'periodOrder':
        return this.text('errors.periodOrder');
      case 'contributionAmount':
        return this.text('errors.contributionAmount');
      case 'maxLength':
        return this.text('errors.maxLength', {
          max: String((error as { maxLength?: number }).maxLength ?? ''),
        });
      default:
        return error.message ?? null;
    }
  }

  private options(ids: readonly string[], group: string) {
    return ids.map((id) => ({ id, name: this.text(`${group}.${id}`) }));
  }

  private text(key: string, params?: Record<string, string>): string {
    return this.transloco.translate(`${DOCUMENTS_I18N_SCOPE}.issue.health.${key}`, params);
  }
}
