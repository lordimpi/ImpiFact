import { IDEMPOTENCY_KEY } from '@impifact/core';
import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import { renderDocumentsRoute } from '../testing/documents-testing';

type Http = Awaited<ReturnType<typeof renderDocumentsRoute>>['http'];

const CUFE = 'a'.repeat(96);

const CUSTOMER = {
  identification_number: '800000001',
  dv: '1',
  type_document_identification_id: 6,
  name: 'CLIENTE DE PRUEBA GOLDEN SAS',
  email: 'cliente.golden@example.com',
};

const SUMMARY = {
  id: 'doc-1',
  kind: 'invoice',
  full_number: 'SETP990000001',
  issue_date: '2026-11-10',
  status: 'Accepted',
  cufe: CUFE,
  customer: CUSTOMER,
  totals: { payable_amount: '1785000.00' },
};

const DETAIL = {
  ...SUMMARY,
  document_type_id: 1,
  lines: [
    {
      line_number: 1,
      code: 'SERV01',
      description: 'Servicio de consultoría',
      invoiced_quantity: '2.000000',
      price_amount: '750000.00',
      unit_measure_id: 70,
      type_item_identification_id: 4,
      line_extension_amount: '1500000.00',
      tax_totals: [
        { tax_id: 1, percent: '19.00', tax_amount: '285000.00', taxable_amount: '1500000.00' },
      ],
    },
  ],
};

const SUBTOTAL = {
  tax_id: 1,
  percent: '19.00',
  tax_amount: '285000.00',
  taxable_amount: '1500000.00',
};
const CALCULATION = {
  allowance_charges: [],
  lines: [
    { allowance_charges: [], line_extension_amount: '1500000.00', tax_subtotals: [SUBTOTAL] },
  ],
  tax_totals: [{ tax_id: 1, tax_amount: '285000.00', tax_subtotals: [SUBTOTAL] }],
  legal_monetary_totals: {
    line_extension_amount: '1500000.00',
    tax_exclusive_amount: '1500000.00',
    tax_inclusive_amount: '1785000.00',
    allowance_total_amount: '0.00',
    charge_total_amount: '0.00',
    pre_paid_amount: '0.00',
    payable_amount: '1785000.00',
  },
};

const ISSUED = {
  message: 'ok',
  QRStr: '',
  urlinvoiceattached: '',
  urlinvoicepdf: '',
  urlinvoicexml: '',
  document: { id: 'note-9', full_number: 'NC1', status: 'Queued' },
};

/** El flujo completo recorre muchas búsquedas por rol en jsdom; con la suite en paralelo pasa de 5 s. */
const LONG_FLOW_MS = 15_000;

const isCalculate = (r: { url: string }) => r.url === '/api/v1/documents/calculate';

function answerConcepts(http: Http, kind: 'credit' | 'debit') {
  const concepts =
    kind === 'credit'
      ? [
          { id: 1, code: '1', name: 'Devolución parcial de los bienes' },
          { id: 2, code: '2', name: 'Anulación de factura electrónica' },
        ]
      : [
          { id: 1, code: '1', name: 'Intereses' },
          { id: 2, code: '2', name: 'Gastos por cobrar' },
        ];
  return waitFor(() =>
    http
      .expectOne(`/api/v1/catalogs/${kind}-note-discrepancy-responses`)
      .flush({ name: 'concepts', version: 'v1', next_cursor: null, items: concepts }),
  );
}

/** Opens the Optimus select named `label` and clicks its option `option`. */
async function choose(label: RegExp, option: string): Promise<void> {
  fireEvent.click(screen.getByRole('combobox', { name: label }));
  fireEvent.click(await screen.findByRole('option', { name: option }));
}

describe('NoteIssuePage', () => {
  // jsdom has no matchMedia nor scrollIntoView; the Optimus select overlay and list use them.
  beforeAll(() => {
    window.matchMedia ??= ((query: string) => ({
      matches: false,
      media: query,
      onchange: null,
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
      addListener: () => undefined,
      removeListener: () => undefined,
      dispatchEvent: () => false,
    })) as typeof window.matchMedia;
    Element.prototype.scrollIntoView ??= () => undefined;
  });

  beforeEach(() => sessionStorage.clear());

  it(
    'issues a credit note for an accepted invoice with the lines of the invoice and the server totals',
    async () => {
      const { http, router } = await renderDocumentsRoute('/documentos/nota-credito');
      expect(
        await screen.findByRole('heading', { level: 1, name: 'Emitir nota crédito' }),
      ).toBeTruthy();
      await answerConcepts(http, 'credit');
      // Sin factura ni totales todavía no hay vista previa.
      expect(
        (screen.getByRole('button', { name: 'Vista previa' }) as HTMLButtonElement).disabled,
      ).toBe(true);

      fireEvent.input(screen.getByLabelText(/Buscar factura/), { target: { value: '990000001' } });
      const search = await waitFor(() => http.expectOne((r) => r.url === '/api/v1/documents'));
      expect(search.request.params.get('kind')).toBe('invoice');
      expect(search.request.params.getAll('status')).toEqual(['Accepted', 'AcceptedWithWarnings']);
      expect(search.request.params.get('number')).toBe('990000001');
      search.flush({ items: [SUMMARY], next_cursor: null });
      fireEvent.click(await screen.findByRole('button', { name: /Elegir SETP990000001/ }));

      (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
      const line = await screen.findByRole('group', { name: 'Línea 1' });
      expect((within(line).getByLabelText(/Código/) as HTMLInputElement).value).toBe('SERV01');
      expect((within(line).getByLabelText(/Cantidad/) as HTMLInputElement).value).toBe('2');

      const calculate = await waitFor(() => http.expectOne(isCalculate));
      expect(calculate.request.body).toEqual({
        lines: [
          {
            quantity: 2,
            unit_price: 750000,
            free_of_charge: false,
            taxes: [{ tax_id: 1, percent: 19 }],
          },
        ],
      });
      calculate.flush(CALCULATION);
      expect((await screen.findByTestId('payable')).textContent).toMatch(/1\.785\.000,00/);

      const submit = screen.getByRole('button', {
        name: 'Emitir nota crédito',
      }) as HTMLButtonElement;
      expect(submit.disabled).toBe(true);
      await choose(/^Concepto de la corrección/, 'Anulación de factura electrónica');
      await waitFor(() => expect(submit.disabled).toBe(false));
      fireEvent.click(submit);

      const issue = await waitFor(() => http.expectOne('/api/v1/documents/credit-notes'));
      expect(issue.request.context.get(IDEMPOTENCY_KEY)).toMatch(/^[0-9a-f-]{36}$/);
      expect(issue.request.body).toMatchObject({
        type_document_id: 4,
        discrepancyresponsecode: 2,
        billing_reference: { number: 'SETP990000001', uuid: CUFE, issue_date: '2026-11-10' },
        customer: { identification_number: '800000001', dv: '1', name: CUSTOMER.name },
        legal_monetary_totals: CALCULATION.legal_monetary_totals,
        tax_totals: [SUBTOTAL],
      });
      expect(issue.request.body.credit_note_lines[0]).toMatchObject({
        code: 'SERV01',
        invoiced_quantity: 2,
        line_extension_amount: '1500000.00',
        tax_totals: [SUBTOTAL],
      });
      expect(issue.request.body.requested_monetary_totals).toBeUndefined();
      // La nota se envía por correo al cliente de la factura (casilla marcada por defecto).
      expect(issue.request.body.sendmail).toBe(true);
      issue.flush(ISSUED);

      await waitFor(() => expect(router.url).toBe('/documentos/note-9'));
    },
    LONG_FLOW_MS,
  );

  it('issues a debit note for the invoice in the link and shows why the API rejects it', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nota-debito?factura=doc-1');
    expect(
      await screen.findByRole('heading', { level: 1, name: 'Emitir nota débito' }),
    ).toBeTruthy();
    await answerConcepts(http, 'debit');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
    expect(await screen.findByText('SETP990000001')).toBeTruthy();

    // La débito empieza con una línea libre (intereses, gastos); las de la factura se copian con un botón.
    const line = await screen.findByRole('group', { name: 'Línea 1' });
    expect((within(line).getByLabelText(/Código/) as HTMLInputElement).value).toBe('');
    fireEvent.click(screen.getByRole('button', { name: 'Copiar las líneas de la factura' }));
    await waitFor(() =>
      expect((within(line).getByLabelText(/Código/) as HTMLInputElement).value).toBe('SERV01'),
    );
    (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
    await screen.findByTestId('payable');
    await choose(/^Concepto de la corrección/, 'Intereses');

    const submit = screen.getByRole('button', { name: 'Emitir nota débito' }) as HTMLButtonElement;
    await waitFor(() => expect(submit.disabled).toBe(false));
    fireEvent.click(submit);
    const issue = await waitFor(() => http.expectOne('/api/v1/documents/debit-notes'));
    expect(issue.request.body).toMatchObject({
      type_document_id: 5,
      discrepancyresponsecode: 1,
      requested_monetary_totals: CALCULATION.legal_monetary_totals,
    });
    expect(issue.request.body.debit_note_lines).toHaveLength(1);
    expect(issue.request.body.legal_monetary_totals).toBeUndefined();
    expect(issue.request.body.sendmail).toBe(true);
    issue.flush(
      {
        status: 422,
        code: 'document.reference_not_accepted',
        message: 'La factura referenciada no está aceptada por la DIAN.',
      },
      { status: 422, statusText: 'Unprocessable Entity' },
    );

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('La factura referenciada no está aceptada por la DIAN.');
  });

  describe('adjustment note', () => {
    const SUPPORT = {
      ...DETAIL,
      id: 'ds-1',
      kind: null,
      document_type_id: 11,
      type_operation_id: 23,
      full_number: 'SEDS984000001',
      cufe: 'c'.repeat(96),
      customer: {
        identification_number: '800000003',
        dv: '4',
        type_document_identification_id: 6,
        name: 'PROVEEDOR NO OBLIGADO',
        phone: '3000000003',
        address: 'CALLE 3 # 3-03',
        merchant_registration: '0000-00',
        municipality_id: 750,
      },
    };

    it(
      'issues an adjustment note for the support document in the link with the seller and its postal code',
      async () => {
        const { http, router } = await renderDocumentsRoute('/documentos/nota-ajuste?soporte=ds-1');
        expect(
          await screen.findByRole('heading', { level: 1, name: 'Emitir nota de ajuste' }),
        ).toBeTruthy();
        (await waitFor(() => http.expectOne('/api/v1/documents/ds-1'))).flush(SUPPORT);
        expect(await screen.findByText('SEDS984000001')).toBeTruthy();
        expect(
          screen.getByRole('heading', { name: 'Documento soporte que se ajusta' }),
        ).toBeTruthy();
        // No catalog request: the five reasons of the adjustment note are fixed by the DIAN.
        http.expectNone((r) => r.url.startsWith('/api/v1/catalogs/'));
        // No preview: the API has none for the support document family. The email goes to the seller.
        expect(screen.queryByRole('button', { name: 'Vista previa' })).toBeNull();
        expect(screen.getByRole('checkbox', { name: /correo al proveedor/ })).toBeTruthy();
        expect(
          screen.getByText(
            'El proveedor no tiene correo en el documento soporte: la nota no se enviará por correo.',
          ),
        ).toBeTruthy();

        const line = await screen.findByRole('group', { name: 'Línea 1' });
        expect((within(line).getByLabelText(/Código/) as HTMLInputElement).value).toBe('SERV01');
        (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
        await screen.findByTestId('payable');

        fireEvent.click(screen.getByRole('combobox', { name: /^Concepto de la corrección/ }));
        const reasons = (await screen.findAllByRole('option')).map((o) => o.textContent?.trim());
        expect(reasons).toHaveLength(5);
        fireEvent.click(
          screen.getByRole('option', {
            name: 'Anulación del documento soporte en adquisiciones efectuadas a sujetos no obligados a expedir factura de venta o documento equivalente',
          }),
        );
        const submit = screen.getByRole('button', {
          name: 'Emitir nota de ajuste',
        }) as HTMLButtonElement;
        // The postal code of the seller is not in the stored document: the person writes it.
        expect(submit.disabled).toBe(true);
        fireEvent.input(screen.getByLabelText(/^Código postal del proveedor/), {
          target: { value: '630001' },
        });
        await waitFor(() => expect(submit.disabled).toBe(false));
        fireEvent.click(submit);

        const issue = await waitFor(() =>
          http.expectOne('/api/v1/documents/support-documents/adjustment-notes'),
        );
        expect(issue.request.context.get(IDEMPOTENCY_KEY)).toMatch(/^[0-9a-f-]{36}$/);
        expect(issue.request.body).toMatchObject({
          type_document_id: 13,
          // The operation and the municipality of the resident seller come from the support document.
          type_operation_id: 23,
          discrepancyresponsecode: 2,
          billing_reference: {
            number: 'SEDS984000001',
            uuid: SUPPORT.cufe,
            issue_date: '2026-11-10',
          },
          seller: {
            identification_number: '800000003',
            dv: '4',
            name: 'PROVEEDOR NO OBLIGADO',
            postal_zone_code: '630001',
            merchant_registration: '0000-00',
            municipality_id: 750,
          },
          legal_monetary_totals: CALCULATION.legal_monetary_totals,
        });
        expect(issue.request.body.customer).toBeUndefined();
        expect(issue.request.body.sendmail).toBeUndefined();
        expect(issue.request.body.credit_note_lines).toHaveLength(1);
        issue.flush({
          ...ISSUED,
          document: { id: 'nds-9', full_number: 'NDS9', status: 'Queued' },
        });

        await waitFor(() => expect(router.url).toBe('/documentos/nds-9'));
      },
      LONG_FLOW_MS,
    );

    /** Opens the note for `support`, flushes its totals and chooses the first concept. */
    async function readyAdjustment(support: object) {
      const rendered = await renderDocumentsRoute('/documentos/nota-ajuste?soporte=ds-1');
      (await waitFor(() => rendered.http.expectOne('/api/v1/documents/ds-1'))).flush(support);
      await screen.findByRole('group', { name: 'Línea 1' });
      (await waitFor(() => rendered.http.expectOne(isCalculate))).flush(CALCULATION);
      await screen.findByTestId('payable');
      await choose(
        /^Concepto de la corrección/,
        'Anulación del documento soporte en adquisiciones efectuadas a sujetos no obligados a expedir factura de venta o documento equivalente',
      );
      const submit = screen.getByRole('button', {
        name: 'Emitir nota de ajuste',
      }) as HTMLButtonElement;
      return { ...rendered, submit };
    }

    it('takes the postal code of the seller from the stored support document and sends it', async () => {
      const { http, submit } = await readyAdjustment({
        ...SUPPORT,
        customer: { ...SUPPORT.customer, postal_zone_code: '190001' },
      });

      // Read-only, like the other seller data: nothing to type.
      expect(screen.queryByRole('textbox', { name: /^Código postal del proveedor/ })).toBeNull();
      expect(screen.getByText('190001')).toBeTruthy();
      await waitFor(() => expect(submit.disabled).toBe(false));
      fireEvent.click(submit);

      const issue = await waitFor(() =>
        http.expectOne('/api/v1/documents/support-documents/adjustment-notes'),
      );
      expect(issue.request.body.seller.postal_zone_code).toBe('190001');
    });

    it('asks a resident seller without a stored postal code for the six digits of Colombia', async () => {
      const { submit } = await readyAdjustment(SUPPORT);
      const postal = screen.getByLabelText(/^Código postal del proveedor/);

      fireEvent.input(postal, { target: { value: '19001' } });
      fireEvent.blur(postal);

      expect(
        await screen.findByText(
          'El código postal de un proveedor en Colombia tiene 6 dígitos (por ejemplo, 190001 en Popayán).',
        ),
      ).toBeTruthy();
      expect(submit.disabled).toBe(true);
      fireEvent.input(postal, { target: { value: '190001' } });
      await waitFor(() => expect(submit.disabled).toBe(false));
    });

    it('keeps the digits-only postal code of a non-resident seller', async () => {
      const { submit } = await readyAdjustment({ ...SUPPORT, type_operation_id: 24 });
      const postal = screen.getByLabelText(/^Código postal del proveedor/);

      fireEvent.input(postal, { target: { value: '10115' } });
      fireEvent.blur(postal);

      await waitFor(() => expect(submit.disabled).toBe(false));
      fireEvent.input(postal, { target: { value: '10-115' } });
      expect(await screen.findByText('El código postal solo lleva dígitos.')).toBeTruthy();
    });

    it('links to the company resolutions when the API says the note resolution is missing', async () => {
      const { http, submit } = await readyAdjustment({
        ...SUPPORT,
        customer: { ...SUPPORT.customer, postal_zone_code: '190001' },
      });
      await waitFor(() => expect(submit.disabled).toBe(false));
      fireEvent.click(submit);

      (
        await waitFor(() => http.expectOne('/api/v1/documents/support-documents/adjustment-notes'))
      ).flush(
        {
          status: 422,
          code: 'validation.failed',
          message: 'La solicitud tiene datos inválidos.',
          errors: {
            type_document_id: [
              'La resolución no está configurada.',
              'Falta la resolución de «Nota de ajuste al documento soporte» (tipo 13) en el ambiente actual: créela en Empresa › Resoluciones.',
            ],
          },
        },
        { status: 422, statusText: 'Unprocessable Entity' },
      );

      const alert = await screen.findByRole('alert');
      expect(alert.textContent).toContain('(tipo 13) en el ambiente actual');
      const link = within(alert).getByRole('link', { name: 'Ir a Empresa › Resoluciones' });
      expect(link.getAttribute('href')).toBe('/empresas/company-1/resoluciones');
    });

    it('searches only accepted support documents and refuses an invoice', async () => {
      const { http } = await renderDocumentsRoute('/documentos/nota-ajuste');
      await screen.findByRole('heading', { level: 1, name: 'Emitir nota de ajuste' });

      fireEvent.input(screen.getByLabelText(/Buscar documento soporte/), {
        target: { value: 'SEDS984000001' },
      });
      const search = await waitFor(() => http.expectOne((r) => r.url === '/api/v1/documents'));
      expect(search.request.params.get('kind')).toBe('support_document');
      expect(search.request.params.getAll('status')).toEqual(['Accepted', 'AcceptedWithWarnings']);
      expect(search.request.params.get('number')).toBe('SEDS984000001');
      search.flush({ items: [{ ...SUMMARY, id: 'doc-1' }], next_cursor: null });
      fireEvent.click(await screen.findByRole('button', { name: /Elegir SETP990000001/ }));

      (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
      expect(
        await screen.findByText(
          'Solo se puede ajustar un documento soporte. Busque el documento soporte que quiere ajustar.',
        ),
      ).toBeTruthy();
    });
  });

  describe('preview', () => {
    beforeEach(() => {
      vi.spyOn(window, 'open');
      URL.createObjectURL = vi.fn(() => 'blob:note');
      URL.revokeObjectURL = vi.fn();
    });

    afterEach(() => vi.restoreAllMocks());

    async function readyNote(kind: 'credit' | 'debit') {
      const path = kind === 'credit' ? 'nota-credito' : 'nota-debito';
      const rendered = await renderDocumentsRoute(`/documentos/${path}?factura=doc-1`);
      await answerConcepts(rendered.http, kind);
      (await waitFor(() => rendered.http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
      if (kind === 'debit') {
        fireEvent.click(
          await screen.findByRole('button', { name: 'Copiar las líneas de la factura' }),
        );
      }
      (await waitFor(() => rendered.http.expectOne(isCalculate))).flush(CALCULATION);
      await screen.findByTestId('payable');
      await choose(
        /^Concepto de la corrección/,
        kind === 'credit' ? 'Devolución parcial de los bienes' : 'Intereses',
      );
      return rendered;
    }

    it('opens the PDF of the credit note in a dialog without issuing it', async () => {
      const { http } = await readyNote('credit');
      const button = screen.getByRole('button', { name: 'Vista previa' }) as HTMLButtonElement;
      await waitFor(() => expect(button.disabled).toBe(false));

      fireEvent.click(button);
      const preview = await waitFor(() => http.expectOne('/api/v1/documents/credit-notes/preview'));
      expect(preview.request.responseType).toBe('blob');
      expect(preview.request.body).toMatchObject({
        type_document_id: 4,
        discrepancyresponsecode: 1,
        legal_monetary_totals: CALCULATION.legal_monetary_totals,
      });
      preview.flush(new Blob(['%PDF-1.7'], { type: 'application/pdf' }));

      const dialog = await screen.findByRole('dialog', { name: 'Vista previa del PDF' });
      expect(dialog.querySelector('iframe')?.getAttribute('src')).toBe('blob:note');
      expect(window.open).not.toHaveBeenCalled();
      http.expectNone('/api/v1/documents/credit-notes');
    });

    it('sends the debit note body to its own preview and explains a 503', async () => {
      const { http } = await readyNote('debit');
      const button = screen.getByRole('button', { name: 'Vista previa' }) as HTMLButtonElement;
      await waitFor(() => expect(button.disabled).toBe(false));

      fireEvent.click(button);
      const preview = await waitFor(() => http.expectOne('/api/v1/documents/debit-notes/preview'));
      expect(preview.request.body).toMatchObject({
        type_document_id: 5,
        requested_monetary_totals: CALCULATION.legal_monetary_totals,
      });
      preview.flush(
        new Blob(
          [JSON.stringify({ status: 503, code: 'pdf.unavailable', message: 'No responde.' })],
          { type: 'application/problem+json' },
        ),
        { status: 503, statusText: 'Service Unavailable' },
      );

      expect(
        await screen.findByText(
          'El servicio que genera el PDF no está disponible en este momento. Intente de nuevo en unos minutos.',
        ),
      ).toBeTruthy();
      expect(screen.queryByRole('dialog', { name: 'Vista previa del PDF' })).toBeNull();
    });
  });

  it('warns when the invoice of the link is not accepted yet', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nota-credito?factura=doc-1');
    await answerConcepts(http, 'credit');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Sent',
    });

    expect(await screen.findByText(/La DIAN todavía no aceptó esta factura/)).toBeTruthy();
  });

  it('does not accept a document that is not an invoice', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nota-credito?factura=doc-1');
    await answerConcepts(http, 'credit');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      kind: 'credit_note',
    });

    expect(await screen.findByText(/Solo se puede corregir una factura/)).toBeTruthy();
    expect(screen.getByLabelText(/Buscar factura/)).toBeTruthy();
  });

  it('is not reachable without the documents:write scope', async () => {
    const { router } = await renderDocumentsRoute('/documentos/nota-debito', {
      scopes: ['documents:read'],
    });

    await waitFor(() => expect(router.url).toBe('/'));
  });
});
