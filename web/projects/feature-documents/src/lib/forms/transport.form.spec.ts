import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  TransportLineModel,
  TransportModel,
  applyTransport,
  createTransportForm,
  emptyTransportLine,
  transportServerErrors,
} from './transport.form';

function transportForm(model: TransportModel) {
  return TestBed.runInInjectionContext(() => createTransportForm(signal(model)));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

/** A line that is an RNDC consignment with every field filled; `overrides` change any of them. */
function consignment(overrides: Partial<TransportLineModel> = {}): TransportLineModel {
  return {
    rndc: true,
    consignmentNumber: '12345678',
    internalNumber: 'REM-001',
    value: 2500000,
    unitMeasureId: '767',
    quantity: 1200.5,
    ...overrides,
  };
}

describe('transport form', () => {
  it('marks every line with is_RNDC and adds the consignment data to the RNDC ones', () => {
    const body = applyTransport(
      { type_document_id: 1, invoice_lines: [{ code: 'FLETE' }, { code: 'CARGUE' }] },
      { lines: [consignment({ consignmentNumber: ' 12345678 ' }), emptyTransportLine()] },
    );

    expect(body.invoice_lines).toEqual([
      {
        code: 'FLETE',
        is_RNDC: true,
        RNDC_consignment_number: '12345678',
        internal_consignment_number: 'REM-001',
        value_consignment: 2500000,
        unit_measure_consignment_id: 767,
        quantity_consignment: 1200.5,
      },
      { code: 'CARGUE', is_RNDC: false },
    ]);
  });

  it('asks for nothing on a line that is not an RNDC consignment', () => {
    expect(transportForm({ lines: [emptyTransportLine()] })().valid()).toBe(true);
  });

  it('requires the five consignment fields on an RNDC line', () => {
    const form = transportForm({
      lines: [
        {
          rndc: true,
          consignmentNumber: '',
          internalNumber: '',
          value: null,
          unitMeasureId: '',
          quantity: null,
        },
      ],
    });
    const line = form.lines[0]!;

    expect(kinds(line.consignmentNumber())).toEqual(['required']);
    expect(kinds(line.internalNumber())).toEqual(['required']);
    expect(kinds(line.value())).toEqual(['required']);
    expect(kinds(line.unitMeasureId())).toEqual(['required']);
    expect(kinds(line.quantity())).toEqual(['required']);
  });

  it('accepts only digits in the RNDC number, a whole value and the lengths the Api accepts', () => {
    const form = transportForm({
      lines: [
        consignment({ consignmentNumber: '12-34', value: 10.5, internalNumber: 'x'.repeat(101) }),
        consignment({ consignmentNumber: '1'.repeat(31) }),
      ],
    });

    expect(kinds(form.lines[0]!.consignmentNumber())).toEqual(['digits']);
    expect(kinds(form.lines[0]!.value())).toEqual(['wholeNumber']);
    expect(kinds(form.lines[0]!.internalNumber())).toEqual(['maxLength']);
    expect(kinds(form.lines[1]!.consignmentNumber())).toEqual(['maxLength']);
  });

  it('puts the Api errors of a consignment on the fields of its line', () => {
    const form = transportForm({ lines: [consignment(), consignment()] });

    const { errors, placed } = transportServerErrors(form, {
      'invoice_lines.1.RNDC_consignment_number': ['El número de remesa debe ser numérico.'],
      'invoice_lines.0.is_RNDC': ['El campo is_RNDC es obligatorio.'],
      'invoice_lines.0.unit_measure_consignment_id': ['La unidad no existe.'],
      'invoice_lines.0.quantity_consignment': ['La cantidad debe ser numérica.'],
      'invoice_lines.0.value_consignment': ['El valor debe ser entero.'],
      'invoice_lines.0.internal_consignment_number': ['Muy largo.'],
      'invoice_lines.0.code': ['Otro error.'],
    });

    expect(errors.map((error) => [error.fieldTree, error.message])).toEqual([
      [form.lines[1]!.consignmentNumber, 'El número de remesa debe ser numérico.'],
      [form.lines[0]!.rndc, 'El campo is_RNDC es obligatorio.'],
      [form.lines[0]!.unitMeasureId, 'La unidad no existe.'],
      [form.lines[0]!.quantity, 'La cantidad debe ser numérica.'],
      [form.lines[0]!.value, 'El valor debe ser entero.'],
      [form.lines[0]!.internalNumber, 'Muy largo.'],
    ]);
    expect(placed).not.toContain('invoice_lines.0.code');
  });
});
