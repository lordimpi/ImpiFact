import { WritableSignal, signal } from '@angular/core';
import { FieldTree, applyEach, form, validate } from '@angular/forms/signals';
import { nitCheckDigit } from '@impifact/core';
import { PlacedServerErrors, lineFieldOf, placeServerErrors } from './server-errors';
import { IssueBody, MandateModel, emptyMandate, emptyMandateLine } from './variant-models';

export { emptyMandate, emptyMandateLine };
export type { MandateLineModel, MandateModel } from './variant-models';

/*
 * Mandate invoice (sale on behalf of third parties; operation 11). The Api route is `issueMandateInvoice`: the body of
 * the national invoice, where each line sold on behalf of a third party carries the mandator's NIT in `agentparty` (1 to
 * 15 digits) and its check digit in `agentparty_dv`, required with the NIT and checked against it. Both are optional per
 * line (php-rules 10.2; `ValidateMandator` in IssueDocumentValidator.cs). The panel asks only for the NIT and computes the
 * check digit with the DIAN modulo 11 (`nitCheckDigit`), so the two cannot disagree.
 */

const NIT = /^\d{1,15}$/;

export type MandateForm = FieldTree<MandateModel>;

/** Creates the form; call it in an injection context (a component field initializer). */
export function createMandateForm(
  model: WritableSignal<MandateModel> = signal(emptyMandate()),
): MandateForm {
  return form(model, (path) => {
    applyEach(path.lines, (line) => {
      validate(line.nit, ({ value }) => {
        const nit = value().trim();
        return nit === '' || NIT.test(nit) ? undefined : { kind: 'nit' };
      });
    });
  });
}

/** The invoice body with the mandator of each line that has one. */
export function applyMandate(body: IssueBody, model: MandateModel): IssueBody {
  if (!model.lines.some((line) => line.nit.trim() !== '')) {
    return body;
  }
  return {
    ...body,
    invoice_lines: (body.invoice_lines ?? []).map((line, index) => {
      const nit = model.lines[index]?.nit.trim() ?? '';
      return nit === '' ? line : { ...line, agentparty: nit, agentparty_dv: nitCheckDigit(nit) };
    }),
  };
}

/** The Api's 422 errors of a mandator (its NIT or its check digit) on the NIT of its line. */
export function mandateServerErrors(
  tree: MandateForm,
  fieldErrors: Readonly<Record<string, readonly string[]>>,
): PlacedServerErrors {
  return placeServerErrors(fieldErrors, (path) => {
    const field = lineFieldOf(path);
    if (!field || (field.name !== 'agentparty' && field.name !== 'agentparty_dv')) {
      return undefined;
    }
    return tree.lines[field.index]?.nit as FieldTree<unknown> | undefined;
  });
}
