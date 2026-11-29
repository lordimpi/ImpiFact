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
  IssueBody,
  TransportLineModel,
  TransportModel,
  emptyTransport,
  emptyTransportLine,
} from './variant-models';

export { emptyTransport, emptyTransportLine };
export type { TransportLineModel, TransportModel };

/*
 * Freight transport invoice (operation 21, code 12). The Api route is `issueTransportInvoice`: the body of the national
 * invoice where every line carries `is_RNDC`. A line that is a consignment of the RNDC (Registro Nacional de Despachos
 * de Carga) also needs its RNDC number (digits), the internal number, the value (whole number), the unit of the catalog
 * and the quantity (php-rules 10.3; `ValidateConsignment` in IssueDocumentValidator.cs, the source of truth).
 */

const DIGITS = /^\d+$/;
/** Lengths the Api accepts. */
const RNDC_NUMBER_MAX = 30;
const INTERNAL_NUMBER_MAX = 100;

export type TransportForm = FieldTree<TransportModel>;

/** Creates the form; call it in an injection context (a component field initializer). */
export function createTransportForm(
  model: WritableSignal<TransportModel> = signal(emptyTransport()),
): TransportForm {
  return form(model, (path) => {
    applyEach(path.lines, (line) => {
      const consignment = ({ valueOf }: Pick<FieldContext<unknown>, 'valueOf'>) =>
        valueOf(line.rndc);
      required(line.consignmentNumber, { when: consignment });
      validate(line.consignmentNumber, (context) => {
        const number = context.value().trim();
        return consignment(context) && number !== '' && !DIGITS.test(number)
          ? { kind: 'digits' }
          : undefined;
      });
      maxLength(line.consignmentNumber, (context) =>
        consignment(context) ? RNDC_NUMBER_MAX : undefined,
      );
      required(line.internalNumber, { when: consignment });
      maxLength(line.internalNumber, (context) =>
        consignment(context) ? INTERNAL_NUMBER_MAX : undefined,
      );
      required(line.value, { when: consignment });
      validate(line.value, (context) => {
        const value = context.value();
        return consignment(context) && value !== null && !Number.isInteger(value)
          ? { kind: 'wholeNumber' }
          : undefined;
      });
      required(line.unitMeasureId, { when: consignment });
      required(line.quantity, { when: consignment });
    });
  });
}

/** The invoice body with `is_RNDC` on every line and the consignment data on the RNDC ones. */
export function applyTransport(body: IssueBody, model: TransportModel): IssueBody {
  return {
    ...body,
    invoice_lines: (body.invoice_lines ?? []).map((line, index) => {
      const transport = model.lines[index] ?? emptyTransportLine();
      if (!transport.rndc) {
        return { ...line, is_RNDC: false };
      }
      return {
        ...line,
        is_RNDC: true,
        RNDC_consignment_number: transport.consignmentNumber.trim(),
        internal_consignment_number: transport.internalNumber.trim(),
        value_consignment: transport.value,
        unit_measure_consignment_id: Number(transport.unitMeasureId),
        quantity_consignment: transport.quantity,
      };
    }),
  };
}

/** Api fields of a line and the panel field that shows their errors. */
const LINE_FIELDS: Readonly<Record<string, keyof TransportLineModel>> = {
  is_RNDC: 'rndc',
  RNDC_consignment_number: 'consignmentNumber',
  internal_consignment_number: 'internalNumber',
  value_consignment: 'value',
  unit_measure_consignment_id: 'unitMeasureId',
  quantity_consignment: 'quantity',
};

/** The Api's 422 errors of the consignment data on the fields of their line. */
export function transportServerErrors(
  tree: TransportForm,
  fieldErrors: Readonly<Record<string, readonly string[]>>,
): PlacedServerErrors {
  return placeServerErrors(fieldErrors, (path) => {
    const field = lineFieldOf(path);
    const name = field && LINE_FIELDS[field.name];
    const line = field && tree.lines[field.index];
    return name && line ? (line[name] as FieldTree<unknown>) : undefined;
  });
}
