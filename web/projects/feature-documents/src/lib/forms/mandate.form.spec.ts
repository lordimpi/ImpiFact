import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  MandateModel,
  applyMandate,
  createMandateForm,
  emptyMandateLine,
  mandateServerErrors,
} from './mandate.form';

function mandateForm(model: MandateModel) {
  return TestBed.runInInjectionContext(() => createMandateForm(signal(model)));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

const lines = () => [
  { code: 'A', description: 'Venta del tercero' },
  { code: 'B', description: 'Venta propia' },
];

describe('mandate form', () => {
  it('adds the mandator NIT and its check digit to the lines that have one', () => {
    const body = applyMandate(
      { type_document_id: 1, invoice_lines: lines() },
      { lines: [{ nit: ' 900123456 ' }, emptyMandateLine()] },
    );

    expect(body.invoice_lines).toEqual([
      { code: 'A', description: 'Venta del tercero', agentparty: '900123456', agentparty_dv: '8' },
      { code: 'B', description: 'Venta propia' },
    ]);
  });

  it('leaves the body alone without mandators', () => {
    const body = { type_document_id: 1, invoice_lines: lines() };

    expect(applyMandate(body, { lines: [emptyMandateLine(), emptyMandateLine()] })).toEqual(body);
  });

  it('accepts an empty NIT and only 1 to 15 digits otherwise', () => {
    const form = mandateForm({
      lines: [{ nit: '' }, { nit: '900123456' }, { nit: '90012345A' }, { nit: '1'.repeat(16) }],
    });

    expect(kinds(form.lines[0]!.nit())).toEqual([]);
    expect(kinds(form.lines[1]!.nit())).toEqual([]);
    expect(kinds(form.lines[2]!.nit())).toEqual(['nit']);
    expect(kinds(form.lines[3]!.nit())).toEqual(['nit']);
  });

  it('puts the Api errors of the mandator on the NIT of its line', () => {
    const form = mandateForm({ lines: [{ nit: '1' }, { nit: '2' }] });

    const { errors, placed } = mandateServerErrors(form, {
      'invoice_lines.1.agentparty_dv': ['El dígito de verificación no corresponde al NIT.'],
      'invoice_lines[0].agentparty': ['El NIT debe tener de 1 a 15 dígitos.'],
      'invoice_lines.5.agentparty': ['Línea que no existe.'],
      'invoice_lines.0.code': ['Otro error.'],
    });

    expect(errors.map((error) => [error.fieldTree, error.message])).toEqual([
      [form.lines[1]!.nit, 'El dígito de verificación no corresponde al NIT.'],
      [form.lines[0]!.nit, 'El NIT debe tener de 1 a 15 dígitos.'],
    ]);
    expect(placed).toEqual(['invoice_lines.1.agentparty_dv', 'invoice_lines[0].agentparty']);
  });
});
