import { WritableSignal, signal } from '@angular/core';
import {
  FieldContext,
  FieldTree,
  SchemaPathTree,
  ValidationError,
  applyEach,
  form,
  maxLength,
  required,
  validate,
} from '@angular/forms/signals';
import { IssueInvoice$Params } from '@impifact/api';

/*
 * Health-sector section of the invoice (Ministerio de Salud, Resolución 948 de 2026, Documento Técnico 2 v001). Only the
 * national invoice (type 1) accepts `health_fields`. The rules mirror the Api validator (`ValidateHealth` in
 * backend/src/ImpiFact.Application/Features/Documents/Issue/IssueDocumentValidator.cs), which stays the source of truth.
 *
 * The invoice carries a single Collection (section 6.a): every user must share the provider, payment method, coverage,
 * contract, policy and reason without contract. The panel asks for those once and copies them to each patient, so the
 * «same collection» error cannot happen. Patient data is RIPS data: the Api only checks it and it does not reach the XML.
 */

/*
 * Ids of the Ministry tables. There is no catalog endpoint for them: they live in the Api as static tables
 * (backend/src/ImpiFact.Application/Features/Documents/Issue/HealthSectorCatalogs.cs). Keep both lists in step; the
 * names are in the feature texts (`issue.health.*`).
 */
/** Health operations (cbc:CustomizationID): 1 SS-CUFE … 7 SS-SinAporte, `HealthSectorCatalogs.Operations`. */
export const HEALTH_OPERATIONS = ['1', '2', '3', '4', '5', '6', '7'] as const;
/** SS-Recaudo: no health extension, so no users (`HealthSectorCatalogs.CollectionOperationId`). */
export const COLLECTION_OPERATION = '5';
/** SS-SinAporte: the extension is optional (`HealthSectorCatalogs.NoContributionOperationId`). */
export const NO_CONTRIBUTION_OPERATION = '7';
/** SISPRO `modalidadPago`, enabled rows 1 to 4 (`HealthSectorCatalogs.PaymentMethods`). */
export const HEALTH_PAYMENT_METHODS = ['1', '2', '3', '4'] as const;
/** SISPRO `coberturaPlan`, 1 to 17 (`HealthSectorCatalogs.Coverages`). */
export const HEALTH_COVERAGES = Array.from({ length: 17 }, (_, index) => String(index + 1));
/** SISPRO `facturaSinContrato`, 1 to 7 (`HealthSectorCatalogs.InvoicesWithoutContract`). */
export const HEALTH_WITHOUT_CONTRACT = ['1', '2', '3', '4', '5', '6', '7'] as const;
/** What backs the service: a contract (CUCON), a policy (SOAT or voluntary plan) or neither. */
export const HEALTH_AGREEMENTS = ['contract', 'policy', 'none'] as const;
/**
 * Collection concepts of the user's contribution, ids of the DIAN catalog `prepaid_payment_types` (1 copago, 2 cuota
 * moderadora, 3 pagos compartidos, 4 anticipo; 5 «no aplica» is left out because it goes with no amount). The Api reads
 * the catalog with `DianCatalog.PrepaidPaymentType`; the panel has no endpoint for it, so the ids are listed here.
 */
export const HEALTH_CONTRIBUTION_CONCEPTS = ['1', '2', '3', '4'] as const;

/** Lengths the Api accepts (`ValidateHealthUser`). */
const PROVIDER_CODE_MAX = 30;
const AGREEMENT_NUMBER_MAX = 100;
const IDENTIFICATION_MAX = 30;
const NAME_MAX = 60;

/** A patient (user) of the invoice; RIPS data, all optional. */
export interface HealthPatientModel {
  identificationNumber: string;
  firstName: string;
  surname: string;
}

export interface HealthModel {
  /** The person chose the «Sector salud» invoice type: without it nothing of this section is checked or sent. */
  enabled: boolean;
  /** Billing period `YYYY-MM-DD`. */
  periodStart: string;
  periodEnd: string;
  operationId: string;
  /** SS-SinAporte only: send the users (and the extension) anyway. */
  includeUsers: boolean;
  providerCode: string;
  paymentMethodId: string;
  coverageId: string;
  /** One of `HEALTH_AGREEMENTS` (text, the value of its select). */
  agreement: string;
  contractNumber: string;
  policyNumber: string;
  /** Reason to bill without a contract; optional and never sent with a contract. */
  withoutContractId: string;
  patients: HealthPatientModel[];
  /**
   * The user's contribution received before the invoice (copago, cuota moderadora…): '' for none, else one of
   * `HEALTH_CONTRIBUTION_CONCEPTS`. It travels as `prepaid_payment` with that concept.
   */
  contributionConceptId: string;
  contributionAmount: number | null;
  /** Day it was received, `YYYY-MM-DD`. */
  contributionDate: string;
}

export type HealthForm = FieldTree<HealthModel>;
export type HealthFieldsBody = NonNullable<IssueInvoice$Params['body']['health_fields']>;
type HealthUserBody = NonNullable<HealthFieldsBody['users_info']>[number];

export function emptyPatient(): HealthPatientModel {
  return { identificationNumber: '', firstName: '', surname: '' };
}

export function emptyHealth(): HealthModel {
  return {
    enabled: false,
    periodStart: '',
    periodEnd: '',
    operationId: '',
    includeUsers: false,
    providerCode: '',
    paymentMethodId: '',
    coverageId: '',
    agreement: 'contract',
    contractNumber: '',
    policyNumber: '',
    withoutContractId: '',
    patients: [],
    contributionConceptId: '',
    contributionAmount: null,
    contributionDate: '',
  };
}

/** The contribution that goes in the invoice, in cents; `null` while the section is off or there is none. */
function contributionCents(model: HealthModel): bigint | null {
  if (!model.enabled || model.contributionConceptId === '' || !model.contributionAmount) {
    return null;
  }
  return toCents(model.contributionAmount);
}

/** A money value (the Api's decimal text or a typed number) in exact cents, without float arithmetic. */
function toCents(value: number | string): bigint {
  const text = typeof value === 'number' ? value.toFixed(2) : value.trim();
  const [units = '0', decimals = ''] = text.replace('-', '').split('.');
  const cents = BigInt(units || '0') * 100n + BigInt((decimals + '00').slice(0, 2));
  return text.startsWith('-') ? -cents : cents;
}

function fromCents(cents: bigint): string {
  const sign = cents < 0n ? '-' : '';
  const absolute = cents < 0n ? -cents : cents;
  return `${sign}${absolute / 100n}.${String(absolute % 100n).padStart(2, '0')}`;
}

/** The server's monetary totals of an invoice (`calculateDocumentTotals`). */
export interface MonetaryTotals {
  pre_paid_amount?: number | string | null;
  payable_amount?: number | string | null;
}

/**
 * The server's totals with the user's contribution: `pre_paid_amount` is the contribution and `payable_amount` drops by
 * it. The DIAN in habilitación accepts a health invoice with `PayableAmount = TaxInclusive − Allowance + Charge` but
 * notifies rule FAU14 when it carries a prepaid amount; it expects the prepaid amount taken off. The Api calculator
 * (`DocumentTotalsCalculator`) does not take it off yet, so the panel does it here, in exact cents, over the server's
 * own values. It never sends `prepaid_payments` to the calculator, so a later server-side fix cannot subtract twice.
 * Returns the same object without a contribution, and `null` when the contribution is larger than the payable amount.
 */
export function contributionTotals<Totals extends MonetaryTotals>(
  totals: Totals,
  model: HealthModel,
): Totals | null {
  const contribution = contributionCents(model);
  if (contribution === null) {
    return totals;
  }
  const payable = toCents(totals.payable_amount ?? '0') - contribution;
  if (payable < 0n) {
    return null;
  }
  return {
    ...totals,
    pre_paid_amount: fromCents(contribution),
    payable_amount: fromCents(payable),
  };
}

/** `prepaid_payment` of the invoice body: the contribution with its concept; `undefined` without one. */
export function buildContributionPayment(model: HealthModel) {
  const contribution = contributionCents(model);
  if (contribution === null) {
    return undefined;
  }
  return {
    idpayment: '1',
    paidamount: fromCents(contribution),
    receiveddate: model.contributionDate,
    prepaid_payment_type_id: Number(model.contributionConceptId),
  };
}

/** What the operation says about `users_info`: at least one, none at all, or the person's choice. */
export function usersRule(operationId: string): 'required' | 'forbidden' | 'optional' | null {
  if (operationId === '') return null;
  if (operationId === COLLECTION_OPERATION) return 'forbidden';
  if (operationId === NO_CONTRIBUTION_OPERATION) return 'optional';
  return 'required';
}

/** Whether the invoice sends users: with the extension, or SS-SinAporte when the person asked for it. */
export function sendsUsers(
  model: Pick<HealthModel, 'enabled' | 'operationId' | 'includeUsers'>,
): boolean {
  if (!model.enabled) return false;
  const rule = usersRule(model.operationId);
  return rule === 'required' || (rule === 'optional' && model.includeUsers);
}

/** Creates the form; call it in an injection context (a component field initializer). */
export function createHealthForm(
  model: WritableSignal<HealthModel> = signal(emptyHealth()),
): HealthForm {
  return form(model, healthRules);
}

type Context = Pick<FieldContext<unknown>, 'valueOf'>;

/** Rules of the section, all off while `enabled` is false. */
export function healthRules(path: SchemaPathTree<HealthModel>): void {
  const enabled = ({ valueOf }: Context) => valueOf(path.enabled);
  const withUsers = ({ valueOf }: Context) =>
    sendsUsers({
      enabled: valueOf(path.enabled),
      operationId: valueOf(path.operationId),
      includeUsers: valueOf(path.includeUsers),
    });

  required(path.periodStart, { when: enabled });
  required(path.periodEnd, { when: enabled });
  validate(path.periodEnd, ({ value, valueOf }) => {
    const start = valueOf(path.periodStart);
    const end = value();
    // ISO dates compare as text.
    return valueOf(path.enabled) && start && end && end < start
      ? { kind: 'periodOrder' }
      : undefined;
  });
  required(path.operationId, { when: enabled });

  required(path.providerCode, { when: withUsers });
  maxLength(path.providerCode, PROVIDER_CODE_MAX);
  required(path.paymentMethodId, { when: withUsers });
  required(path.coverageId, { when: withUsers });
  required(path.contractNumber, {
    when: (context) => withUsers(context) && context.valueOf(path.agreement) === 'contract',
  });
  maxLength(path.contractNumber, AGREEMENT_NUMBER_MAX);
  required(path.policyNumber, {
    when: (context) => withUsers(context) && context.valueOf(path.agreement) === 'policy',
  });
  maxLength(path.policyNumber, AGREEMENT_NUMBER_MAX);

  const withContribution = ({ valueOf }: Context) =>
    valueOf(path.enabled) && valueOf(path.contributionConceptId) !== '';
  required(path.contributionAmount, { when: withContribution });
  required(path.contributionDate, { when: withContribution });
  validate(path.contributionAmount, (context) => {
    const amount = context.value();
    const valid = amount === null || (amount > 0 && Number(amount.toFixed(2)) === amount);
    return withContribution(context) && !valid ? { kind: 'contributionAmount' } : undefined;
  });

  applyEach(path.patients, (patient) => {
    maxLength(patient.identificationNumber, IDENTIFICATION_MAX);
    maxLength(patient.firstName, NAME_MAX);
    maxLength(patient.surname, NAME_MAX);
  });
}

/** The Collection every user shares, as the Api names it. */
function collectionOf(model: HealthModel): HealthUserBody {
  const user: HealthUserBody = {
    provider_code: model.providerCode.trim(),
    health_contracting_payment_method_id: Number(model.paymentMethodId),
    health_coverage_id: Number(model.coverageId),
  };
  if (model.agreement === 'contract') {
    user.contract_number = model.contractNumber.trim();
    return user;
  }
  if (model.agreement === 'policy') {
    user.policy_number = model.policyNumber.trim();
  }
  if (model.withoutContractId !== '') {
    user.health_invoice_without_contract_id = Number(model.withoutContractId);
  }
  return user;
}

/** The patient fields that have a value. */
function patientOf(patient: HealthPatientModel): HealthUserBody {
  const user: HealthUserBody = {};
  const fields = [
    ['identification_number', patient.identificationNumber],
    ['first_name', patient.firstName],
    ['surname', patient.surname],
  ] as const;
  for (const [name, value] of fields) {
    if (value.trim()) user[name] = value.trim();
  }
  return user;
}

/** `health_fields` of the invoice body; `undefined` while the section is off. */
export function buildHealthFields(model: HealthModel): HealthFieldsBody | undefined {
  if (!model.enabled) {
    return undefined;
  }
  const fields: HealthFieldsBody = {
    invoice_period_start_date: model.periodStart,
    invoice_period_end_date: model.periodEnd,
    health_type_operation_id: Number(model.operationId),
  };
  if (sendsUsers(model)) {
    const collection = collectionOf(model);
    fields.users_info =
      model.patients.length > 0
        ? model.patients.map((patient) => ({ ...collection, ...patientOf(patient) }))
        : [collection];
  }
  return fields;
}

const HEALTH_PREFIX = 'health_fields.';

/** Api fields of a user that the panel asks for once, in the shared section. */
const SHARED_FIELDS: Readonly<Record<string, keyof HealthModel>> = {
  provider_code: 'providerCode',
  health_contracting_payment_method_id: 'paymentMethodId',
  health_coverage_id: 'coverageId',
  contract_number: 'contractNumber',
  policy_number: 'policyNumber',
  health_invoice_without_contract_id: 'withoutContractId',
};

const PATIENT_FIELDS: Readonly<Record<string, keyof HealthPatientModel>> = {
  identification_number: 'identificationNumber',
  first_name: 'firstName',
  surname: 'surname',
};

/** Fields of `health_fields` itself; `users_info` (users required or forbidden) depends on the operation. */
const TOP_FIELDS: Readonly<Record<string, keyof HealthModel>> = {
  invoice_period_start_date: 'periodStart',
  invoice_period_end_date: 'periodEnd',
  health_type_operation_id: 'operationId',
  users_info: 'operationId',
};

/**
 * The Api's 422 errors of `health_fields` as server errors on their panel fields (`submit` shows them until the field
 * changes). `placed` lists the Api keys that found a field, so the page leaves only the rest in its general notice. A
 * field gets the first message that reaches it.
 */
export function healthServerErrors(
  tree: HealthForm,
  fieldErrors: Readonly<Record<string, readonly string[]>>,
): { errors: ValidationError.WithFieldTree[]; placed: string[] } {
  const errors: ValidationError.WithFieldTree[] = [];
  const placed: string[] = [];
  const taken = new Set<unknown>();
  for (const [key, messages] of Object.entries(fieldErrors)) {
    const message = messages[0];
    const target = message ? fieldOf(tree, key) : undefined;
    if (!target) continue;
    placed.push(key);
    if (taken.has(target)) continue;
    taken.add(target);
    errors.push({ kind: 'server', message, fieldTree: target });
  }
  return { errors, placed };
}

/** Fields of the `prepaid_payment` the contribution becomes. */
const CONTRIBUTION_FIELDS: Readonly<Record<string, keyof HealthModel>> = {
  'prepaid_payment.paidamount': 'contributionAmount',
  'prepaid_payment.receiveddate': 'contributionDate',
  'prepaid_payment.prepaid_payment_type_id': 'contributionConceptId',
};

function fieldOf(tree: HealthForm, key: string): FieldTree<unknown> | undefined {
  const contribution = CONTRIBUTION_FIELDS[key];
  if (contribution) return tree[contribution] as FieldTree<unknown>;
  if (!key.startsWith(HEALTH_PREFIX)) return undefined;
  // `users_info[1].x` and `users_info.1.x` are the same path.
  const path = key.slice(HEALTH_PREFIX.length).replace(/\[(\d+)\]/g, '.$1');
  const top = TOP_FIELDS[path];
  if (top) return tree[top] as FieldTree<unknown>;

  const user = /^users_info\.(\d+)\.(\w+)$/.exec(path);
  if (!user) return undefined;
  const [, index, name] = user as unknown as [string, string, string];
  const shared = SHARED_FIELDS[name];
  if (shared) return tree[shared] as FieldTree<unknown>;
  const patientField = PATIENT_FIELDS[name];
  const patient = tree.patients[Number(index)];
  return patientField && patient ? (patient[patientField] as FieldTree<unknown>) : undefined;
}
