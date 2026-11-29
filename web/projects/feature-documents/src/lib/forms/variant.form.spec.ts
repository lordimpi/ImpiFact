import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { INVOICE_VARIANTS, hasPreview, issueOperationOf } from './variant.form';
import {
  VariantFields,
  VariantFieldsStore,
  emptyExport,
  emptyExportLine,
  emptyTransportLine,
  withLineCount,
  withLineRemoved,
} from './variant-models';

describe('invoice variants', () => {
  it('lists the standard invoice first and then each variant', () => {
    expect(INVOICE_VARIANTS).toEqual([
      'standard',
      'aiu',
      'mandate',
      'transport',
      'export',
      'health',
    ]);
  });

  it('issues each variant on its own Api route; the health sector uses the national invoice', () => {
    const paths = INVOICE_VARIANTS.map((variant) => issueOperationOf(variant).PATH);

    expect(paths).toEqual([
      '/api/v1/documents/invoices',
      '/api/v1/documents/invoices/aiu',
      '/api/v1/documents/invoices/mandate',
      '/api/v1/documents/invoices/transport',
      '/api/v1/documents/invoices/export',
      '/api/v1/documents/invoices',
    ]);
  });

  it('previews only what the Api previews: the national invoice, with or without the health sector', () => {
    expect(INVOICE_VARIANTS.filter(hasPreview)).toEqual(['standard', 'health']);
  });

  it('keeps the per-line data of a variant aligned with the invoice lines', () => {
    const model = { lines: [{ nit: '1' }, { nit: '2' }] };
    const empty = () => ({ nit: '' });

    expect(withLineCount(model, 3, empty)).toEqual({
      lines: [{ nit: '1' }, { nit: '2' }, { nit: '' }],
    });
    expect(withLineCount(model, 1, empty)).toEqual({ lines: [{ nit: '1' }] });
    expect(withLineCount(model, 2, empty)).toBe(model);
    expect(withLineRemoved(model, 0)).toEqual({ lines: [{ nit: '2' }] });
    expect(model.lines).toHaveLength(2);
  });

  it('removes the per-line data of every variant with the invoice line and attaches one card form at a time', () => {
    const store = TestBed.runInInjectionContext(() => new VariantFieldsStore());
    store.mandate.set({ lines: [{ nit: '1' }, { nit: '2' }] });
    store.transport.set({ lines: [emptyTransportLine(), { ...emptyTransportLine(), rndc: true }] });
    store.export.set({
      ...emptyExport(),
      lines: [emptyExportLine(), { brand: 'B', modelName: '' }],
    });

    store.removeLine(0);

    expect(store.mandate().lines).toEqual([{ nit: '2' }]);
    expect(store.transport().lines.map((line) => line.rndc)).toEqual([true]);
    expect(store.export().lines).toEqual([{ brand: 'B', modelName: '' }]);

    const fields = (): VariantFields => ({
      valid: signal(true),
      dirty: signal(false),
      apply: (body) => body,
      submit: async () => undefined,
    });
    const first = fields();
    const second = fields();
    const detachFirst = store.attach(first);
    store.attach(second);
    detachFirst();
    expect(store.active()).toBe(second);
  });
});
