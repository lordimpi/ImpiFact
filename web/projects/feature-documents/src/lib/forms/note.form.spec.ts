import { DocumentDetailResponse, DocumentTotalsCalculation } from '@impifact/api';
import { buildNoteBody, emptyNote } from './note.form';

const CALCULATION = {
  allowance_charges: [],
  lines: [],
  tax_totals: [],
  legal_monetary_totals: { line_extension_amount: '0.00', payable_amount: '0.00' },
} as unknown as DocumentTotalsCalculation;

const support = (type_operation_id: number): DocumentDetailResponse => ({
  document_type_id: 11,
  type_operation_id,
  full_number: 'SEDS984000001',
  cufe: 'c'.repeat(96),
  issue_date: '2026-11-10',
  customer: {
    identification_number: 'XE0000000002',
    type_document_identification_id: 8,
    name: 'X',
  },
});

describe('note form', () => {
  it('sends the operation of the support document in its adjustment note', () => {
    const note = { ...emptyNote(), discrepancyCode: '2', sellerPostalCode: '630001' };

    expect(buildNoteBody('adjustment', note, support(24), CALCULATION).type_operation_id).toBe(24);
    expect(buildNoteBody('adjustment', note, support(23), CALCULATION).type_operation_id).toBe(23);
  });

  it('keeps the credit note without an operation, as before', () => {
    const note = { ...emptyNote(), discrepancyCode: '2' };

    expect(
      buildNoteBody('credit', note, support(10), CALCULATION).type_operation_id,
    ).toBeUndefined();
  });
});
