import { Injectable, Signal, signal } from '@angular/core';
import type { ValidationError } from '@angular/forms/signals';
import type { IssueInvoice$Params } from '@impifact/api';
import type { PlacedServerErrors } from './server-errors';

/*
 * Data of the AIU, mandate, transport and export variants of the invoice, held by the issue page so it survives a change
 * of invoice type and the per-line data follows the lines removed. The rules, the body and the Api errors of each
 * variant live in its form (`aiu.form.ts`, `mandate.form.ts`, `transport.form.ts`, `export.form.ts`), which only its
 * deferred card loads: that keeps them out of the feature bundle. The card attaches its form to the page while shown.
 */

export type IssueBody = IssueInvoice$Params['body'];
export type FieldErrors = Readonly<Record<string, readonly string[]>>;

export interface AiuModel {
  /** Object of the contract (`noteAIU`). */
  note: string;
}

/** The mandator of one invoice line; the index matches the line. */
export interface MandateLineModel {
  /** NIT of the mandator; '' when the line is the company's own sale. */
  nit: string;
}

export interface MandateModel {
  lines: MandateLineModel[];
}

/** The transport data of one invoice line; the index matches the line. */
export interface TransportLineModel {
  /** The line is an RNDC consignment (`is_RNDC`). */
  rndc: boolean;
  /** `RNDC_consignment_number`. */
  consignmentNumber: string;
  /** `internal_consignment_number`. */
  internalNumber: string;
  /** `value_consignment`, a whole number. */
  value: number | null;
  /** `unit_measure_consignment_id`: id of the `unit-measures` catalog as text (the value of its combobox). */
  unitMeasureId: string;
  /** `quantity_consignment`. */
  quantity: number | null;
}

export interface TransportModel {
  lines: TransportLineModel[];
}

/** Brand and model of one invoice line; the index matches the line. */
export interface ExportLineModel {
  brand: string;
  modelName: string;
}

export interface ExportModel {
  /** `deliveryterms.loss_risk_responsibility_code`, one of `EXPORT_INCOTERMS`. */
  incoterm: string;
  /** `deliveryterms.special_terms`: how the transport costs are paid. */
  specialTerms: string;
  /** `deliveryterms.loss_risk`: who bears the risk of loss. */
  lossRisk: string;
  /** `idcurrency`, id of the `currencies` catalog as text; '' keeps the company currency (pesos). */
  currencyId: string;
  /** `calculationrate`: pesos per unit of the currency, agreed with the buyer or the TRM. */
  calculationRate: number | null;
  /** `calculationratedate`, `YYYY-MM-DD`. */
  rateDate: string;
  /** `customer.country_id`, id of the `countries` catalog as text; '' keeps the customer's saved address. */
  countryId: string;
  /** `customer.municipality_name` and `customer.state_name` of a buyer abroad. */
  cityName: string;
  stateName: string;
  lines: ExportLineModel[];
}

export function emptyAiu(): AiuModel {
  return { note: '' };
}

export function emptyMandateLine(): MandateLineModel {
  return { nit: '' };
}

export function emptyMandate(): MandateModel {
  return { lines: [] };
}

export function emptyTransportLine(): TransportLineModel {
  return {
    rndc: false,
    consignmentNumber: '',
    internalNumber: '',
    value: null,
    unitMeasureId: '',
    quantity: null,
  };
}

export function emptyTransport(): TransportModel {
  return { lines: [] };
}

export function emptyExportLine(): ExportLineModel {
  return { brand: '', modelName: '' };
}

export function emptyExport(): ExportModel {
  return {
    incoterm: '',
    specialTerms: '',
    lossRisk: '',
    currencyId: '',
    calculationRate: null,
    rateDate: '',
    countryId: '',
    cityName: '',
    stateName: '',
    lines: [],
  };
}

/** Issues the invoice; `place` puts the Api's 422 errors on the variant's fields. */
export type SendIssue = (
  place: (errors: FieldErrors) => PlacedServerErrors,
) => Promise<ValidationError.WithFieldTree[] | undefined>;

/** The form of the chosen variant, as its card attaches it to the page. */
export interface VariantFields {
  readonly valid: Signal<boolean>;
  readonly dirty: Signal<boolean>;
  /** The invoice body with the variant's fields. */
  apply(body: IssueBody): IssueBody;
  /** Submits the variant's form with `send`; its 422 errors stay on the fields until they change. */
  submit(send: SendIssue): Promise<void>;
}

/** The per-line data of a variant with exactly `count` lines: the missing ones empty, the extra ones out. */
export function withLineCount<Line, Model extends { lines: Line[] }>(
  model: Model,
  count: number,
  empty: () => Line,
): Model {
  if (model.lines.length === count) {
    return model;
  }
  const lines = model.lines.slice(0, count);
  while (lines.length < count) lines.push(empty());
  return { ...model, lines };
}

/** The per-line data of a variant without the line `index`, removed from the invoice. */
export function withLineRemoved<Model extends { lines: unknown[] }>(
  model: Model,
  index: number,
): Model {
  return { ...model, lines: model.lines.filter((_, i) => i !== index) };
}

/** Data of the variants of one issue page (provided by the page) and the form of the card on screen. */
@Injectable()
export class VariantFieldsStore {
  readonly aiu = signal(emptyAiu());
  readonly mandate = signal(emptyMandate());
  readonly transport = signal(emptyTransport());
  readonly export = signal(emptyExport());

  private readonly attached = signal<VariantFields | null>(null);
  /** The form of the variant card on screen; `null` while none is (standard invoice, health or still loading). */
  readonly active = this.attached.asReadonly();

  /** A card shows its form; the returned function takes it away again (when the card goes). */
  attach(fields: VariantFields): () => void {
    this.attached.set(fields);
    return () => {
      if (this.attached() === fields) this.attached.set(null);
    };
  }

  /** The invoice line `index` was removed: so is its per-line data. */
  removeLine(index: number): void {
    this.mandate.update((model) => withLineRemoved(model, index));
    this.transport.update((model) => withLineRemoved(model, index));
    this.export.update((model) => withLineRemoved(model, index));
  }
}
