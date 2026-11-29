import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  EXPORT_INCOTERMS,
  ExportModel,
  applyExport,
  createExportForm,
  emptyExport,
  emptyExportLine,
  exportServerErrors,
} from './export.form';

/** Delivery terms filled; `overrides` change any field. */
function exportModel(overrides: Partial<ExportModel> = {}): ExportModel {
  return {
    ...emptyExport(),
    incoterm: 'FOB',
    specialTerms: 'Transporte pagado por el comprador',
    lossRisk: 'El riesgo pasa al comprador a bordo del buque',
    lines: [emptyExportLine()],
    ...overrides,
  };
}

function exportForm(model: ExportModel) {
  return TestBed.runInInjectionContext(() => createExportForm(signal(model)));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

const base = () => ({
  type_document_id: 1,
  customer: { identification_number: '800000001', name: 'Comprador', municipality_id: 149 },
  invoice_lines: [{ code: 'CAFE' }],
});

describe('export form', () => {
  it('offers the Incoterms the Api accepts, without DPU', () => {
    expect([...EXPORT_INCOTERMS].sort()).toEqual(
      ['CFR', 'CIF', 'CIP', 'CPT', 'DAP', 'DAT', 'DDP', 'EXW', 'FAS', 'FCA', 'FOB'].sort(),
    );
  });

  it('turns the invoice into type 2 with its delivery terms, in pesos and for the customer as saved', () => {
    expect(applyExport(base(), exportModel())).toEqual({
      ...base(),
      type_document_id: 2,
      deliveryterms: {
        special_terms: 'Transporte pagado por el comprador',
        loss_risk_responsibility_code: 'FOB',
        loss_risk: 'El riesgo pasa al comprador a bordo del buque',
      },
    });
  });

  it('adds the foreign currency with its exchange rate, the buyer abroad and the line brand and model', () => {
    const body = applyExport(
      base(),
      exportModel({
        currencyId: '149',
        calculationRate: 4012.35,
        rateDate: '2026-11-14',
        countryId: '65',
        cityName: ' Miami ',
        stateName: 'Florida',
        lines: [{ brand: ' Origen ', modelName: '' }],
      }),
    );

    expect(body.idcurrency).toBe(149);
    expect(body.calculationrate).toBe(4012.35);
    expect(body.calculationratedate).toBe('2026-11-14');
    expect(body.customer).toEqual({
      ...base().customer,
      country_id: 65,
      municipality_name: 'Miami',
      state_name: 'Florida',
    });
    expect(body.invoice_lines).toEqual([{ code: 'CAFE', brandname: 'Origen' }]);
  });

  it('requires the Incoterm and both delivery texts', () => {
    const form = exportForm(emptyExport());

    expect(kinds(form.incoterm())).toEqual(['required']);
    expect(kinds(form.specialTerms())).toEqual(['required']);
    expect(kinds(form.lossRisk())).toEqual(['required']);
    expect(exportForm(exportModel())().valid()).toBe(true);
  });

  it('requires a positive exchange rate and its date only with a foreign currency', () => {
    const form = exportForm(exportModel({ currencyId: '149' }));

    expect(kinds(form.calculationRate())).toEqual(['required']);
    expect(kinds(form.rateDate())).toEqual(['required']);
    expect(
      kinds(exportForm(exportModel({ currencyId: '149', calculationRate: 0 })).calculationRate()),
    ).toEqual(['positive']);
    expect(kinds(exportForm(exportModel()).calculationRate())).toEqual([]);
  });

  it('keeps the texts within the lengths the Api accepts', () => {
    const form = exportForm(
      exportModel({
        specialTerms: 'x'.repeat(501),
        countryId: '65',
        cityName: 'x'.repeat(101),
        lines: [{ brand: 'x'.repeat(301), modelName: '' }],
      }),
    );

    expect(kinds(form.specialTerms())).toEqual(['maxLength']);
    expect(kinds(form.cityName())).toEqual(['maxLength']);
    expect(kinds(form.lines[0]!.brand())).toEqual(['maxLength']);
  });

  it('puts the Api errors of the export fields on their panel fields', () => {
    const form = exportForm(exportModel({ currencyId: '149', countryId: '65' }));

    const { errors, placed } = exportServerErrors(form, {
      'deliveryterms.loss_risk_responsibility_code': ['Incoterm no válido.'],
      deliveryterms: ['Faltan los términos de entrega.'],
      'deliveryterms.special_terms': ['Obligatorio.'],
      'deliveryterms.loss_risk': ['Obligatorio también.'],
      calculationrate: ['La tasa debe ser mayor que 0.'],
      calculationratedate: ['Falta la fecha de la tasa.'],
      idcurrency: ['Moneda desconocida.'],
      'customer.state_name': ['Estado muy largo.'],
      'customer.municipality_name': ['Ciudad muy larga.'],
      'customer.country_id': ['País desconocido.'],
      'invoice_lines.0.modelname': ['Modelo muy largo.'],
      'invoice_lines.0.brandname': ['Marca muy larga.'],
      'customer.email': ['Sin campo propio.'],
    });

    expect(errors.map((error) => [error.fieldTree, error.message])).toEqual([
      [form.incoterm, 'Incoterm no válido.'],
      [form.specialTerms, 'Obligatorio.'],
      [form.lossRisk, 'Obligatorio también.'],
      [form.calculationRate, 'La tasa debe ser mayor que 0.'],
      [form.rateDate, 'Falta la fecha de la tasa.'],
      [form.currencyId, 'Moneda desconocida.'],
      [form.stateName, 'Estado muy largo.'],
      [form.cityName, 'Ciudad muy larga.'],
      [form.countryId, 'País desconocido.'],
      [form.lines[0]!.modelName, 'Modelo muy largo.'],
      [form.lines[0]!.brand, 'Marca muy larga.'],
    ]);
    expect(placed).toContain('deliveryterms');
    expect(placed).not.toContain('customer.email');
  });
});
