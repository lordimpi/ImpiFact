import { WritableSignal, signal } from '@angular/core';
import {
  FieldContext,
  FieldTree,
  applyEach,
  form,
  maxLength,
  required,
  validate,
} from '@angular/forms/signals';
import { PlacedServerErrors, lineFieldOf, placeServerErrors } from './server-errors';
import {
  ExportLineModel,
  ExportModel,
  IssueBody,
  emptyExport,
  emptyExportLine,
} from './variant-models';

export { emptyExport, emptyExportLine };
export type { ExportLineModel, ExportModel };

/*
 * Export invoice (document type 2, operation 10). The Api route is `issueExportInvoice`: the body of the national invoice
 * with `type_document_id` 2 and `deliveryterms` (required: Incoterm, how the transport costs are paid and who bears the
 * risk). Optional: a foreign currency with its exchange rate and date, the city and state of a buyer outside Colombia
 * and the brand and model of each line (php-rules 11; `ValidateExport` in IssueDocumentValidator.cs, the source of
 * truth). The supplement K (`k_supplement`) is optional in the Api and the panel does not send it.
 */

/** Incoterms the Api accepts (the PHP list: the `incoterms` catalog without DPU, php-rules 11, item 2). */
export const EXPORT_INCOTERMS = [
  'EXW',
  'FCA',
  'FAS',
  'FOB',
  'CFR',
  'CIF',
  'CPT',
  'CIP',
  'DAP',
  'DAT',
  'DDP',
] as const;
/** Codes of the company currency and of Colombia in the `currencies` and `countries` catalogs. */
export const LOCAL_CURRENCY_CODE = 'COP';
export const COLOMBIA_CODE = 'CO';

/** Lengths the Api accepts. */
const TERMS_MAX = 500;
const PLACE_MAX = 100;
const ITEM_MAX = 300;

export type ExportForm = FieldTree<ExportModel>;
type Context = Pick<FieldContext<unknown>, 'valueOf'>;

/** Creates the form; call it in an injection context (a component field initializer). */
export function createExportForm(
  model: WritableSignal<ExportModel> = signal(emptyExport()),
): ExportForm {
  return form(model, (path) => {
    required(path.incoterm);
    required(path.specialTerms);
    maxLength(path.specialTerms, TERMS_MAX);
    required(path.lossRisk);
    maxLength(path.lossRisk, TERMS_MAX);

    // The panel lists only foreign currencies: any chosen one needs its exchange rate and its date.
    const foreign = ({ valueOf }: Context) => valueOf(path.currencyId) !== '';
    required(path.calculationRate, { when: foreign });
    validate(path.calculationRate, (context) => {
      const rate = context.value();
      return foreign(context) && rate !== null && !(rate > 0) ? { kind: 'positive' } : undefined;
    });
    required(path.rateDate, { when: foreign });

    const abroad = ({ valueOf }: Context) => valueOf(path.countryId) !== '';
    maxLength(path.cityName, (context) => (abroad(context) ? PLACE_MAX : undefined));
    maxLength(path.stateName, (context) => (abroad(context) ? PLACE_MAX : undefined));

    applyEach(path.lines, (line) => {
      maxLength(line.brand, ITEM_MAX);
      maxLength(line.modelName, ITEM_MAX);
    });
  });
}

/** The fields of `values` that have text, trimmed, with their Api names. */
function texts(values: Record<string, string>): Record<string, string> {
  const result: Record<string, string> = {};
  for (const [name, value] of Object.entries(values)) {
    if (value.trim()) result[name] = value.trim();
  }
  return result;
}

/** The invoice body as an export invoice. */
export function applyExport(body: IssueBody, model: ExportModel): IssueBody {
  const result: IssueBody = {
    ...body,
    type_document_id: 2,
    deliveryterms: {
      special_terms: model.specialTerms.trim(),
      loss_risk_responsibility_code: model.incoterm,
      loss_risk: model.lossRisk.trim(),
    },
    invoice_lines: (body.invoice_lines ?? []).map((line, index) => {
      const item = model.lines[index] ?? emptyExportLine();
      return { ...line, ...texts({ brandname: item.brand, modelname: item.modelName }) };
    }),
  };
  if (model.currencyId !== '') {
    result.idcurrency = Number(model.currencyId);
    result.calculationrate = model.calculationRate;
    result.calculationratedate = model.rateDate;
  }
  if (model.countryId !== '') {
    result.customer = {
      ...body.customer,
      country_id: Number(model.countryId),
      ...texts({ municipality_name: model.cityName, state_name: model.stateName }),
    };
  }
  return result;
}

/** Api fields of the export invoice and the panel field that shows their errors. */
const FIELDS: Readonly<Record<string, keyof ExportModel>> = {
  deliveryterms: 'incoterm',
  'deliveryterms.loss_risk_responsibility_code': 'incoterm',
  'deliveryterms.special_terms': 'specialTerms',
  'deliveryterms.loss_risk': 'lossRisk',
  idcurrency: 'currencyId',
  calculationrate: 'calculationRate',
  calculationratedate: 'rateDate',
  'customer.country_id': 'countryId',
  'customer.municipality_name': 'cityName',
  'customer.state_name': 'stateName',
};

const LINE_FIELDS: Readonly<Record<string, keyof ExportLineModel>> = {
  brandname: 'brand',
  modelname: 'modelName',
};

/** The Api's 422 errors of the export fields on their panel fields. */
export function exportServerErrors(
  tree: ExportForm,
  fieldErrors: Readonly<Record<string, readonly string[]>>,
): PlacedServerErrors {
  return placeServerErrors(fieldErrors, (path) => {
    const top = FIELDS[path];
    if (top) return tree[top] as FieldTree<unknown>;
    const field = lineFieldOf(path);
    const name = field && LINE_FIELDS[field.name];
    const line = field && tree.lines[field.index];
    return name && line ? (line[name] as FieldTree<unknown>) : undefined;
  });
}
