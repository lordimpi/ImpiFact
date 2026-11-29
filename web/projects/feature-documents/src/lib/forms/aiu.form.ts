import { WritableSignal, signal } from '@angular/core';
import { FieldTree, form, maxLength, required } from '@angular/forms/signals';
import { InvoiceLineModel, emptyLine } from './invoice.form';
import { PlacedServerErrors, placeServerErrors } from './server-errors';
import { AiuModel, IssueBody, emptyAiu } from './variant-models';

export { emptyAiu };
export type { AiuModel };

/*
 * AIU invoice (administration, contingencies and profit; operation 9), as a works contract. The Api route is
 * `issueAiuInvoice`: the body of the national invoice plus `noteAIU`, the object of the contract. The rules mirror the
 * Api validator (`ValidateVariant` in backend/src/ImpiFact.Application/Features/Documents/Issue/IssueDocumentValidator.cs,
 * php-rules 10.1), which stays the source of truth. Administration, contingencies and profit are ordinary lines; only
 * the line whose description is exactly «Administración» carries the note «Contrato de servicios AIU por concepto de:
 * {noteAIU}» in the XML.
 */

/** The exact line description that carries the AIU note in the XML (php-rules 10.1, item 3). */
export const AIU_ADMINISTRATION = 'Administración';
/** The three AIU lines, in the order the contracts list them. */
const AIU_LINE_NAMES = [AIU_ADMINISTRATION, 'Imprevistos', 'Utilidad'] as const;
/** Length the Api accepts for `noteAIU`. */
const NOTE_MAX = 2000;

export type AiuForm = FieldTree<AiuModel>;

/** Creates the form; call it in an injection context (a component field initializer). */
export function createAiuForm(model: WritableSignal<AiuModel> = signal(emptyAiu())): AiuForm {
  return form(model, (path) => {
    required(path.note);
    maxLength(path.note, NOTE_MAX);
  });
}

/** Empty administration, contingencies and profit lines; the person fills in the code, price and tax. */
export function aiuLines(): InvoiceLineModel[] {
  return AIU_LINE_NAMES.map((description) => ({ ...emptyLine(), description }));
}

/** Whether some line will carry the AIU note: its description is exactly «Administración». */
export function hasAdministrationLine(lines: readonly Pick<InvoiceLineModel, 'description'>[]) {
  return lines.some((line) => line.description === AIU_ADMINISTRATION);
}

/** The invoice body with `noteAIU`. */
export function applyAiu(body: IssueBody, model: AiuModel): IssueBody {
  return { ...body, noteAIU: model.note.trim() };
}

/** The Api's 422 errors of the AIU fields on their panel fields. */
export function aiuServerErrors(
  tree: AiuForm,
  fieldErrors: Readonly<Record<string, readonly string[]>>,
): PlacedServerErrors {
  return placeServerErrors(fieldErrors, (path) =>
    path === 'noteAIU' ? (tree.note as FieldTree<unknown>) : undefined,
  );
}
