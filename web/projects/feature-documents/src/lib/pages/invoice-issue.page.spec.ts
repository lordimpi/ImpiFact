import { IDEMPOTENCY_KEY } from '@impifact/core';
import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import { renderDocumentsRoute } from '../testing/documents-testing';

const CUSTOMER = {
  id: 'cus-1',
  identification_number: '800000001',
  dv: '1',
  type_document_identification_id: 6,
  name: 'CLIENTE DE PRUEBA GOLDEN SAS',
  email: 'cliente.golden@example.com',
};

const PRODUCT = {
  id: 'p-1',
  code: 'SERV01',
  name: 'Servicio de consultoría',
  unit_price: '1500000.00',
  unit_measure_id: 70,
  type_item_identification_id: 4,
  tax_id: 1,
  tax_percent: '19.00',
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

/** El flujo completo recorre muchas búsquedas por rol en jsdom; con la suite en paralelo pasa de 5 s. */
const LONG_FLOW_MS = 15_000;

const isCalculate = (r: { url: string }) => r.url === '/api/v1/documents/calculate';

async function chooseCustomer(http: Awaited<ReturnType<typeof renderDocumentsRoute>>['http']) {
  fireEvent.input(await screen.findByLabelText(/Buscar cliente/), { target: { value: 'golden' } });
  const search = await waitFor(() => http.expectOne((r) => r.url === '/api/v1/customers'));
  expect(search.request.params.get('search')).toBe('golden');
  search.flush({ items: [CUSTOMER], next_cursor: null });
  fireEvent.click(
    await screen.findByRole('button', { name: /Elegir CLIENTE DE PRUEBA GOLDEN SAS/ }),
  );
}

async function addProduct(http: Awaited<ReturnType<typeof renderDocumentsRoute>>['http']) {
  fireEvent.input(screen.getByLabelText(/Agregar un producto/), { target: { value: 'serv' } });
  const search = await waitFor(() => http.expectOne((r) => r.url === '/api/v1/products'));
  expect(search.request.params.get('search')).toBe('serv');
  search.flush({ items: [PRODUCT], next_cursor: null });
  fireEvent.click(await screen.findByRole('button', { name: /Agregar Servicio de consultoría/ }));
}

/** A customer and a product line with the server totals: only the variant's fields are missing. */
async function readyToIssue() {
  const rendered = await renderDocumentsRoute('/documentos/nuevo');
  await chooseCustomer(rendered.http);
  await addProduct(rendered.http);
  (await waitFor(() => rendered.http.expectOne(isCalculate))).flush(CALCULATION);
  await screen.findByTestId('payable');
  return rendered;
}

const ISSUED = {
  message: 'ok',
  QRStr: '',
  urlinvoiceattached: '',
  urlinvoicepdf: '',
  urlinvoicexml: '',
  document: { id: 'doc-9', full_number: 'SETP990000009', status: 'Queued' },
};

/** Opens the Optimus select named `label` and clicks its option `option`. */
async function choose(label: RegExp, option: string): Promise<void> {
  fireEvent.click(screen.getByRole('combobox', { name: label }));
  fireEvent.click(await screen.findByRole('option', { name: option }));
}

describe('InvoiceIssuePage', () => {
  // jsdom has no matchMedia nor scrollIntoView; the Optimus select and date picker overlays use them.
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

  it(
    'takes the totals from the server and issues with them and an Idempotency-Key',
    async () => {
      const { http, router } = await renderDocumentsRoute('/documentos/nuevo');
      expect(await screen.findByRole('heading', { level: 1, name: 'Emitir factura' })).toBeTruthy();
      expect(
        screen.getByRole('link', { name: 'Crear un cliente nuevo' }).getAttribute('href'),
      ).toBe('/clientes/nuevo');

      await chooseCustomer(http);
      expect(screen.getByText('Cliente elegido')).toBeTruthy();
      await addProduct(http);

      const calculate = await waitFor(() => http.expectOne(isCalculate));
      expect(calculate.request.body).toEqual({
        lines: [
          {
            quantity: 1,
            unit_price: 1500000,
            free_of_charge: false,
            taxes: [{ tax_id: 1, percent: 19 }],
          },
        ],
      });
      calculate.flush(CALCULATION);

      const payable = await screen.findByTestId('payable');
      expect(payable.textContent).toMatch(/1\.785\.000,00/);

      fireEvent.click(screen.getByRole('button', { name: 'Emitir factura' }));
      const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
      const key = issue.request.context.get(IDEMPOTENCY_KEY);
      expect(key).toMatch(/^[0-9a-f-]{36}$/);
      expect(issue.request.body.legal_monetary_totals).toEqual(CALCULATION.legal_monetary_totals);
      expect(issue.request.body.invoice_lines[0].line_extension_amount).toBe('1500000.00');
      expect(issue.request.body.invoice_lines[0].tax_totals).toEqual([SUBTOTAL]);
      expect(issue.request.body.tax_totals).toEqual([SUBTOTAL]);
      expect(issue.request.body.customer.identification_number).toBe('800000001');
      issue.flush({
        message: 'ok',
        QRStr: '',
        urlinvoiceattached: '',
        urlinvoicepdf: '',
        urlinvoicexml: '',
        document: { id: 'doc-9', full_number: 'SETP990000009', status: 'Queued' },
      });

      await waitFor(() => expect(router.url).toBe('/documentos/doc-9'));
    },
    LONG_FLOW_MS,
  );

  it(
    'issues on credit with the payment method, the due date of the date picker and the duration',
    async () => {
      const { http } = await renderDocumentsRoute('/documentos/nuevo');
      await chooseCustomer(http);
      await addProduct(http);
      (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
      await screen.findByTestId('payable');

      expect(screen.getByRole('combobox', { name: /^Forma de pago/ }).textContent?.trim()).toBe(
        'Contado',
      );
      await choose(/^Forma de pago/, 'Crédito');
      await choose(/^Medio de pago/, 'Transferencia débito bancaria');
      const dueDate = await screen.findByRole('combobox', { name: /^Fecha de vencimiento/ });
      expect(dueDate.getAttribute('placeholder')).toBe('dd/mm/aaaa');
      fireEvent.keyDown(dueDate, { key: '1' });
      fireEvent.input(dueDate, { target: { value: '15/12/2026' } });
      fireEvent.input(screen.getByLabelText(/Plazo en días/), { target: { value: '30' } });
      http.match(isCalculate).forEach((request) => request.flush(CALCULATION));

      const submit = screen.getByRole('button', { name: 'Emitir factura' }) as HTMLButtonElement;
      await waitFor(() => expect(submit.disabled).toBe(false));
      fireEvent.click(submit);
      const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
      expect(issue.request.body.payment_form).toEqual([
        {
          payment_form_id: 2,
          payment_method_id: 47,
          payment_due_date: '2026-12-15',
          duration_measure: 30,
        },
      ]);
    },
    LONG_FLOW_MS,
  );

  it('recalculates when a line changes and blocks the issue until the totals are current', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nuevo');
    await chooseCustomer(http);
    await addProduct(http);
    (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
    await screen.findByTestId('payable');

    const line = await screen.findByRole('group', { name: 'Línea 1' });
    fireEvent.input(within(line).getByLabelText(/Cantidad/), { target: { value: '2' } });

    expect(
      (screen.getByRole('button', { name: 'Emitir factura' }) as HTMLButtonElement).disabled,
    ).toBe(true);
    const again = await waitFor(() => http.expectOne(isCalculate));
    expect(again.request.body.lines[0].quantity).toBe(2);
    again.flush(
      { code: 'validation.failed', errors: { 'lines[0].quantity': ['Mal'] } },
      { status: 422, statusText: 'Unprocessable Entity' },
    );

    expect(await screen.findByText(/No se pudieron calcular los totales/)).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Calcular de nuevo' }));
    (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
    await screen.findByTestId('payable');
  });

  it('does not issue without a customer and explains why', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nuevo');
    await screen.findByRole('heading', { name: 'Emitir factura' });
    fireEvent.click(screen.getByRole('button', { name: 'Agregar línea libre' }));
    const line = await screen.findByRole('group', { name: 'Línea 1' });
    fireEvent.input(within(line).getByLabelText(/Código/), { target: { value: 'X1' } });
    fireEvent.input(within(line).getByLabelText(/Descripción/), { target: { value: 'Libre' } });
    fireEvent.input(within(line).getByLabelText(/Precio unitario/), { target: { value: '100' } });
    (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
    await screen.findByTestId('payable');

    expect(
      (screen.getByRole('button', { name: 'Emitir factura' }) as HTMLButtonElement).disabled,
    ).toBe(true);
    expect(screen.getByText(/Para emitir elija el cliente/)).toBeTruthy();
    http.expectNone('/api/v1/documents/invoices');
  });

  describe('preview', () => {
    beforeEach(() => {
      vi.spyOn(window, 'open');
      URL.createObjectURL = vi.fn(() => 'blob:preview');
      URL.revokeObjectURL = vi.fn();
    });

    afterEach(() => vi.restoreAllMocks());

    async function readyToIssue() {
      const rendered = await renderDocumentsRoute('/documentos/nuevo');
      await chooseCustomer(rendered.http);
      await addProduct(rendered.http);
      (await waitFor(() => rendered.http.expectOne(isCalculate))).flush(CALCULATION);
      await screen.findByTestId('payable');
      return rendered;
    }

    it('shows the PDF of the current invoice in a dialog without issuing it', async () => {
      const { http } = await readyToIssue();

      fireEvent.click(screen.getByRole('button', { name: 'Vista previa' }));
      const preview = await waitFor(() => http.expectOne('/api/v1/documents/invoices/preview'));
      expect(preview.request.method).toBe('POST');
      expect(preview.request.responseType).toBe('blob');
      expect(preview.request.body.legal_monetary_totals).toEqual(CALCULATION.legal_monetary_totals);
      expect(preview.request.body.invoice_lines[0].line_extension_amount).toBe('1500000.00');
      preview.flush(new Blob(['%PDF-1.7'], { type: 'application/pdf' }));

      // El PDF se muestra dentro del panel, sin ventanas emergentes que el navegador pueda bloquear.
      const dialog = await screen.findByRole('dialog', { name: 'Vista previa del PDF' });
      expect(dialog.querySelector('iframe')?.getAttribute('src')).toBe('blob:preview');
      expect(window.open).not.toHaveBeenCalled();
      expect(screen.getByRole('button', { name: 'Descargar PDF' })).toBeTruthy();
      http.expectNone('/api/v1/documents/invoices');

      fireEvent.click(screen.getByRole('button', { name: 'Cerrar la vista previa' }));
      await waitFor(() => expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:preview'));
    });

    it('explains a 503 when the PDF service is not available', async () => {
      const { http } = await readyToIssue();

      fireEvent.click(screen.getByRole('button', { name: 'Vista previa' }));
      const preview = await waitFor(() => http.expectOne('/api/v1/documents/invoices/preview'));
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

    it('is disabled until the invoice can be issued', async () => {
      await renderDocumentsRoute('/documentos/nuevo');
      const button = (await screen.findByRole('button', {
        name: 'Vista previa',
      })) as HTMLButtonElement;
      expect(button.disabled).toBe(true);
    });
  });

  describe('plan packages', () => {
    it('hides «Factura del sector salud» when the plan does not include the health package', async () => {
      await renderDocumentsRoute('/documentos/nuevo', {}, ['invoice']);

      fireEvent.click(await screen.findByRole('combobox', { name: /^Tipo de factura/ }));

      expect(await screen.findByRole('option', { name: /^Factura AIU/ })).toBeTruthy();
      expect(screen.queryByRole('option', { name: 'Factura del sector salud' })).toBeNull();
    });

    it('offers «Factura del sector salud» when the plan includes it', async () => {
      await renderDocumentsRoute('/documentos/nuevo', {}, ['invoice', 'health_invoice']);

      fireEvent.click(await screen.findByRole('combobox', { name: /^Tipo de factura/ }));

      expect(await screen.findByRole('option', { name: 'Factura del sector salud' })).toBeTruthy();
    });

    it(
      'shows the message of a family the plan does not include (403)',
      async () => {
        const { http, toasts } = await renderDocumentsRoute('/documentos/nuevo');
        await chooseCustomer(http);
        await addProduct(http);
        (await waitFor(() => http.expectOne(isCalculate))).flush(CALCULATION);
        await screen.findByTestId('payable');

        fireEvent.click(screen.getByRole('button', { name: 'Emitir factura' }));
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
        issue.flush(
          {
            code: 'plan.family_not_included',
            message:
              'El plan de la empresa no incluye la factura electrónica y sus notas. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan.',
          },
          { status: 403, statusText: 'Forbidden' },
        );

        // Core shows an error without field errors as a toast, with the Api's message.
        await waitFor(() =>
          expect(toasts.toasts().map((toast) => toast.text)).toContain(
            'El plan de la empresa no incluye la factura electrónica y sus notas. Solicite a su proveedor de ImpiFact que agregue ese paquete al plan.',
          ),
        );
      },
      LONG_FLOW_MS,
    );
  });

  describe('health sector', () => {
    function typeDate(label: RegExp, value: string): void {
      const input = screen.getByRole('combobox', { name: label });
      fireEvent.keyDown(input, { key: '1' });
      fireEvent.input(input, { target: { value } });
    }

    /** Chooses the health-sector invoice type and fills the period and the operation. */
    async function fillHealth(operation: string): Promise<void> {
      await choose(/^Tipo de factura/, 'Factura del sector salud');
      // The health card is a deferred block: it appears once its chunk loads.
      await screen.findByRole('combobox', { name: /^Inicio del periodo facturado/ });
      typeDate(/^Inicio del periodo facturado/, '01/11/2026');
      typeDate(/^Fin del periodo facturado/, '14/11/2026');
      await choose(/^Tipo de operación del sector salud/, operation);
    }

    async function fillCollection(): Promise<void> {
      fireEvent.input(await screen.findByLabelText(/^Código del prestador/), {
        target: { value: '1100100001' },
      });
      await choose(/^Modalidad de pago/, 'Pago por evento');
      await choose(
        /^Cobertura o plan de beneficios/,
        'Plan de beneficios en salud financiado con UPC, régimen contributivo',
      );
      fireEvent.input(screen.getByLabelText(/^Número del contrato/), {
        target: { value: 'CUCON-0001' },
      });
    }

    const submitButton = () =>
      screen.getByRole('button', { name: 'Emitir factura' }) as HTMLButtonElement;

    it(
      'shows its fields only when chosen and sends health_fields with the shared data',
      async () => {
        const { http } = await readyToIssue();
        expect(screen.queryByText(/Inicio del periodo facturado/)).toBeNull();

        await fillHealth('SS-CUFE: aporte del usuario soportado con factura electrónica');
        expect(submitButton().disabled).toBe(true);
        await fillCollection();
        fireEvent.click(screen.getByRole('button', { name: 'Agregar usuario' }));
        const patient = await screen.findByRole('group', { name: 'Usuario 1' });
        fireEvent.input(within(patient).getByLabelText(/Número de documento/), {
          target: { value: '1010' },
        });

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
        expect(issue.request.body.health_fields).toEqual({
          invoice_period_start_date: '2026-11-01',
          invoice_period_end_date: '2026-11-14',
          health_type_operation_id: 1,
          users_info: [
            {
              provider_code: '1100100001',
              health_contracting_payment_method_id: 4,
              health_coverage_id: 16,
              contract_number: 'CUCON-0001',
              identification_number: '1010',
            },
          ],
        });
      },
      LONG_FLOW_MS,
    );

    it(
      'hides the provider and the users for SS-Recaudo and sends only the period and the operation',
      async () => {
        const { http } = await readyToIssue();
        await fillHealth('SS-Recaudo: cobro al usuario del copago o la cuota moderadora');

        expect(
          await screen.findByText(
            'Esta operación no lleva los datos del prestador ni de los usuarios.',
          ),
        ).toBeTruthy();
        expect(screen.queryByLabelText(/^Código del prestador/)).toBeNull();
        expect(screen.queryByRole('button', { name: 'Agregar usuario' })).toBeNull();

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
        expect(issue.request.body.health_fields).toEqual({
          invoice_period_start_date: '2026-11-01',
          invoice_period_end_date: '2026-11-14',
          health_type_operation_id: 5,
        });
      },
      LONG_FLOW_MS,
    );

    it(
      'takes the copay off the payable amount it shows and sends it as a prepaid payment (FAU14)',
      async () => {
        const { http } = await readyToIssue();
        await fillHealth('SS-CUFE: aporte del usuario soportado con factura electrónica');
        await fillCollection();

        await choose(/^Concepto del aporte/, 'Copago');
        fireEvent.input(await screen.findByLabelText(/^Valor recibido/), {
          target: { value: '1785000.01' },
        });
        typeDate(/^Fecha en que se recibió/, '14/11/2026');
        expect(
          await screen.findByText(
            'El aporte del usuario no puede superar el valor a pagar de la factura.',
          ),
        ).toBeTruthy();
        expect(submitButton().disabled).toBe(true);

        fireEvent.input(screen.getByLabelText(/^Valor recibido/), { target: { value: '3300' } });
        await waitFor(() =>
          expect(screen.getByTestId('payable').textContent).toMatch(/1\.781\.700,00/),
        );
        expect(screen.getByText('Anticipos')).toBeTruthy();
        // The calculation the server makes does not change: the panel never asks it twice for the copay.
        http.expectNone(isCalculate);

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices'));
        expect(issue.request.body.prepaid_payment).toEqual({
          idpayment: '1',
          paidamount: '3300.00',
          receiveddate: '2026-11-14',
          prepaid_payment_type_id: 1,
        });
        expect(issue.request.body.legal_monetary_totals).toEqual({
          ...CALCULATION.legal_monetary_totals,
          pre_paid_amount: '3300.00',
          payable_amount: '1781700.00',
        });
      },
      LONG_FLOW_MS,
    );

    it(
      'explains a missing required field after the person leaves it',
      async () => {
        await readyToIssue();
        await fillHealth(
          'SS-CUDE: aporte del usuario soportado con documento equivalente electrónico',
        );

        const provider = await screen.findByLabelText(/^Código del prestador/);
        fireEvent.blur(provider);

        expect(await screen.findByText('Escriba el código del prestador.')).toBeTruthy();
        expect(provider.getAttribute('aria-invalid')).toBe('true');
        expect(submitButton().disabled).toBe(true);
      },
      LONG_FLOW_MS,
    );

    it(
      'shows a 422 on a health field next to that field',
      async () => {
        const { http } = await readyToIssue();
        await fillHealth('SS-CUFE: aporte del usuario soportado con factura electrónica');
        await fillCollection();
        await waitFor(() => expect(submitButton().disabled).toBe(false));

        fireEvent.click(submitButton());
        (await waitFor(() => http.expectOne('/api/v1/documents/invoices'))).flush(
          {
            code: 'validation.failed',
            message: 'La solicitud tiene errores de validación.',
            errors: {
              'health_fields.users_info.0.provider_code': ['El código del prestador no existe.'],
              'invoice_lines.0.code': ['El código de la línea es inválido.'],
            },
          },
          { status: 422, statusText: 'Unprocessable Entity' },
        );

        const provider = screen.getByLabelText(/^Código del prestador/);
        const field = provider.closest('.ui-field') as HTMLElement;
        expect(await within(field).findByText('El código del prestador no existe.')).toBeTruthy();
        expect(provider.getAttribute('aria-invalid')).toBe('true');
        // What has no field of its own stays in the general notice, without repeating the placed one.
        const notice = screen.getByRole('alert');
        expect(within(notice).getByText('El código de la línea es inválido.')).toBeTruthy();
        expect(within(notice).queryByText('El código del prestador no existe.')).toBeNull();

        // Fixing the field clears the server error.
        fireEvent.input(provider, { target: { value: '1100100002' } });
        await waitFor(() =>
          expect(within(field).queryByText('El código del prestador no existe.')).toBeNull(),
        );
      },
      LONG_FLOW_MS,
    );
  });

  describe('invoice types', () => {
    const submitButton = () =>
      screen.getByRole('button', { name: 'Emitir factura' }) as HTMLButtonElement;

    it(
      'shows only the fields of the chosen invoice type',
      async () => {
        await readyToIssue();
        expect(screen.queryByLabelText(/^Objeto del contrato/)).toBeNull();
        expect(screen.queryByText(/Inicio del periodo facturado/)).toBeNull();

        await choose(/^Tipo de factura/, 'Factura AIU (administración, imprevistos y utilidad)');
        expect(await screen.findByLabelText(/^Objeto del contrato/)).toBeTruthy();
        expect(screen.queryByText(/NIT del mandante/)).toBeNull();

        await choose(/^Tipo de factura/, 'Factura de mandato (venta por cuenta de terceros)');
        expect(await screen.findByLabelText(/^NIT del mandante/)).toBeTruthy();
        expect(screen.queryByLabelText(/^Objeto del contrato/)).toBeNull();

        await choose(/^Tipo de factura/, 'Factura estándar');
        await waitFor(() => expect(screen.queryByLabelText(/^NIT del mandante/)).toBeNull());
      },
      LONG_FLOW_MS,
    );

    it(
      'issues an AIU invoice on its route and shows the 422 of the contract object on that field',
      async () => {
        const { http } = await readyToIssue();
        await choose(/^Tipo de factura/, 'Factura AIU (administración, imprevistos y utilidad)');
        const note = await screen.findByLabelText(/^Objeto del contrato/);
        expect(
          screen.getByText(
            'Ninguna línea se llama «Administración»: la nota del contrato no saldrá en la factura.',
          ),
        ).toBeTruthy();
        expect(submitButton().disabled).toBe(true);

        fireEvent.input(note, { target: { value: 'Remodelación de oficinas' } });
        await waitFor(() => expect(submitButton().disabled).toBe(false));
        // The preview checks only the national invoice rules: it is off for the variants.
        expect(
          (screen.getByRole('button', { name: 'Vista previa' }) as HTMLButtonElement).disabled,
        ).toBe(true);
        fireEvent.click(submitButton());

        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices/aiu'));
        expect(issue.request.body.noteAIU).toBe('Remodelación de oficinas');
        expect(issue.request.body.type_document_id).toBe(1);
        issue.flush(
          {
            code: 'validation.failed',
            message: 'La solicitud tiene errores de validación.',
            errors: { noteAIU: ['El objeto del contrato es demasiado largo.'] },
          },
          { status: 422, statusText: 'Unprocessable Entity' },
        );

        const field = note.closest('.ui-field') as HTMLElement;
        expect(
          await within(field).findByText('El objeto del contrato es demasiado largo.'),
        ).toBeTruthy();
        expect(note.getAttribute('aria-invalid')).toBe('true');
      },
      LONG_FLOW_MS,
    );

    it(
      'adds the AIU lines with the description that carries the contract note',
      async () => {
        await readyToIssue();
        await choose(/^Tipo de factura/, 'Factura AIU (administración, imprevistos y utilidad)');
        fireEvent.click(
          await screen.findByRole('button', {
            name: 'Agregar las líneas de administración, imprevistos y utilidad',
          }),
        );

        await waitFor(() =>
          expect(
            screen
              .getAllByLabelText(/^Descripción/)
              .map((input) => (input as HTMLInputElement).value),
          ).toEqual(['Servicio de consultoría', 'Administración', 'Imprevistos', 'Utilidad']),
        );
        await waitFor(() =>
          expect(screen.queryByText(/Ninguna línea se llama «Administración»/)).toBeNull(),
        );
      },
      LONG_FLOW_MS,
    );

    it(
      'issues a mandate invoice with the mandator and its check digit on the line',
      async () => {
        const { http } = await readyToIssue();
        await choose(/^Tipo de factura/, 'Factura de mandato (venta por cuenta de terceros)');
        const nit = await screen.findByLabelText(/^NIT del mandante/);
        fireEvent.input(nit, { target: { value: '900123456' } });
        expect(await screen.findByText('Dígito de verificación: 8')).toBeTruthy();

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices/mandate'));
        expect(issue.request.body.invoice_lines[0].agentparty).toBe('900123456');
        expect(issue.request.body.invoice_lines[0].agentparty_dv).toBe('8');
        issue.flush(ISSUED);
      },
      LONG_FLOW_MS,
    );

    it(
      'issues a transport invoice that marks a line without RNDC consignment',
      async () => {
        const { http } = await readyToIssue();
        await choose(/^Tipo de factura/, 'Factura de transporte de carga');
        const rndc = await screen.findByRole('checkbox', {
          name: 'Esta línea es una remesa del RNDC',
        });
        fireEvent.click(rndc);
        expect(await screen.findByLabelText(/^Número de la remesa en el RNDC/)).toBeTruthy();
        expect(submitButton().disabled).toBe(true);
        fireEvent.click(rndc);

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices/transport'));
        expect(issue.request.body.invoice_lines[0].is_RNDC).toBe(false);
        expect(issue.request.body.invoice_lines[0].RNDC_consignment_number).toBeUndefined();
      },
      LONG_FLOW_MS,
    );

    it(
      'issues an export invoice as type 2 with its delivery terms',
      async () => {
        const { http } = await readyToIssue();
        await choose(/^Tipo de factura/, 'Factura de exportación');
        await screen.findByRole('combobox', { name: /^Incoterm/ });
        expect(submitButton().disabled).toBe(true);

        await choose(/^Incoterm/, 'FOB: franco a bordo');
        fireEvent.input(screen.getByLabelText(/^Condiciones del transporte/), {
          target: { value: 'Flete pagado por el comprador' },
        });
        fireEvent.input(screen.getByLabelText(/^Responsable del riesgo/), {
          target: { value: 'El comprador desde el puerto' },
        });

        await waitFor(() => expect(submitButton().disabled).toBe(false));
        fireEvent.click(submitButton());
        const issue = await waitFor(() => http.expectOne('/api/v1/documents/invoices/export'));
        expect(issue.request.body.type_document_id).toBe(2);
        expect(issue.request.body.deliveryterms).toEqual({
          special_terms: 'Flete pagado por el comprador',
          loss_risk_responsibility_code: 'FOB',
          loss_risk: 'El comprador desde el puerto',
        });
        expect(issue.request.body.idcurrency).toBeUndefined();
      },
      LONG_FLOW_MS,
    );
  });

  it('is not reachable without the documents:write scope', async () => {
    const { router } = await renderDocumentsRoute('/documentos/nuevo', {
      scopes: ['documents:read'],
    });

    await waitFor(() => expect(router.url).toBe('/'));
  });
});
