import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import { renderDocumentsRoute } from '../testing/documents-testing';

export const DETAIL = {
  id: 'doc-1',
  full_number: 'SETP990000002',
  kind: 'invoice',
  issue_date: '2026-11-14',
  issue_time: '10:05:00',
  status: 'Queued',
  email_status: 'NotSent',
  cufe: 'cufe-123',
  track_id: null,
  dian_status_code: null,
  dian_status_description: null,
  notes: 'Gracias por su compra',
  customer: {
    name: 'CLIENTE DE PRUEBA GOLDEN SAS',
    identification_number: '800000001',
    dv: '1',
    email: 'cliente.golden@example.com',
  },
  lines: [
    {
      line_number: 1,
      code: 'SERV01',
      description: 'Servicio de consultoría',
      invoiced_quantity: '1',
      price_amount: '1500000.00',
      line_extension_amount: '1500000.00',
    },
  ],
  taxes: [{ tax_id: 1, percent: '19.00', tax_amount: '285000.00', taxable_amount: '1500000.00' }],
  totals: {
    line_extension_amount: '1500000.00',
    tax_exclusive_amount: '1500000.00',
    tax_inclusive_amount: '1785000.00',
    allowance_total_amount: '0.00',
    charge_total_amount: '0.00',
    pre_paid_amount: '0.00',
    payable_amount: '1785000.00',
  },
};

const flushMicrotasks = () => new Promise((resolve) => setTimeout(resolve));

describe('DocumentDetailPage', () => {
  afterEach(() => vi.useRealTimers());

  it('shows the header, customer, lines, totals and DIAN status of the document', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Rejected',
      dian_status_code: '99',
      dian_status_description: 'Regla FAD06: el CUFE no es válido.',
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: 'Factura SETP990000002' }),
    ).toBeTruthy();
    const breadcrumb = screen.getByRole('navigation', { name: 'Ruta de navegación' });
    expect(within(breadcrumb).getByRole('link', { name: 'Documentos' }).getAttribute('href')).toBe(
      '/documentos',
    );
    expect(within(breadcrumb).getByText('SETP990000002').getAttribute('aria-current')).toBe('page');
    expect(screen.getByText('Rechazado')).toBeTruthy();
    expect(screen.getByText('CLIENTE DE PRUEBA GOLDEN SAS')).toBeTruthy();
    const line = screen.getByText('Servicio de consultoría').closest('tr')!;
    expect(within(line).getByText('SERV01')).toBeTruthy();
    expect(screen.getByText('Regla FAD06: el CUFE no es válido.')).toBeTruthy();
    expect(screen.getAllByText(/1\.785\.000,00/).length).toBeGreaterThan(0);
    expect(screen.getByText(/IVA 19/)).toBeTruthy();
    // Sin aceptación no hay PDF ni acciones de correo.
    expect(screen.queryByRole('button', { name: 'PDF' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Reenviar correo al cliente' })).toBeNull();
    expect(screen.getByRole('button', { name: 'XML firmado' })).toBeTruthy();
  });

  it('polls with backoff while the document is pending and stops when it is accepted', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
    expect(await screen.findByText('En cola')).toBeTruthy();
    expect(screen.getByText('Consultando el estado en la DIAN…')).toBeTruthy();

    await vi.advanceTimersByTimeAsync(2_000);
    http.expectOne('/api/v1/documents/doc-1').flush({ ...DETAIL, status: 'Sent' });
    expect(await screen.findByText('Enviado a la DIAN')).toBeTruthy();

    await vi.advanceTimersByTimeAsync(3_000);
    http.expectNone('/api/v1/documents/doc-1');
    await vi.advanceTimersByTimeAsync(1_000);
    http.expectOne('/api/v1/documents/doc-1').flush({ ...DETAIL, status: 'Accepted' });

    expect(await screen.findByText('Aceptado')).toBeTruthy();
    expect(screen.queryByText('Consultando el estado en la DIAN…')).toBeNull();
    expect(screen.getByRole('button', { name: 'PDF' })).toBeTruthy();
    await vi.advanceTimersByTimeAsync(120_000);
    http.expectNone('/api/v1/documents/doc-1');
  });

  it('stops polling when the page is left', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const { http, router } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(DETAIL);
    await screen.findByText('En cola');

    await router.navigateByUrl('/');
    await flushMicrotasks();
    await vi.advanceTimersByTimeAsync(60_000);

    http.expectNone('/api/v1/documents/doc-1');
  });

  it('links an accepted invoice to its credit and debit notes', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Accepted',
    });

    const credit = await screen.findByRole('link', { name: 'Emitir nota crédito' });
    expect(credit.getAttribute('href')).toBe('/documentos/nota-credito?factura=doc-1');
    expect(screen.getByRole('link', { name: 'Emitir nota débito' }).getAttribute('href')).toBe(
      '/documentos/nota-debito?factura=doc-1',
    );
  });

  it('does not offer notes for a note', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      kind: 'credit_note',
      status: 'Accepted',
    });

    await screen.findByRole('button', { name: 'Regenerar PDF' });
    expect(screen.queryByRole('link', { name: 'Emitir nota crédito' })).toBeNull();
  });

  it('runs the actions of an accepted document', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:doc');
    URL.revokeObjectURL = vi.fn();
    const { http, toasts } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Accepted',
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Regenerar PDF' }));
    const regenerate = await waitFor(() =>
      http.expectOne('/api/v1/documents/doc-1/pdf/regenerate'),
    );
    expect(regenerate.request.method).toBe('POST');
    regenerate.flush({ success: true });
    await waitFor(() =>
      expect(toasts.toasts().map((toast) => toast.text)).toEqual(['El PDF se está regenerando.']),
    );

    fireEvent.click(screen.getByRole('button', { name: 'ZIP del correo' }));
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1/files/zip'))).flush(
      new Blob(['zip']),
    );
    await waitFor(() => expect(URL.createObjectURL).toHaveBeenCalled());
  });

  it('offers the adjustment note on an accepted support document and names its seller', async () => {
    const { http } = await renderDocumentsRoute('/documentos/ds-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/ds-1'))).flush({
      ...DETAIL,
      id: 'ds-1',
      full_number: 'SEDS984000001',
      kind: 'support_document',
      document_type_id: 11,
      status: 'Accepted',
      cufe: 'cuds-1',
      customer: { name: 'PROVEEDOR NO OBLIGADO', identification_number: '800000003', dv: '4' },
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: /Documento soporte SEDS984000001/ }),
    ).toBeTruthy();
    expect(screen.getByRole('link', { name: 'Emitir nota de ajuste' }).getAttribute('href')).toBe(
      '/documentos/nota-ajuste?soporte=ds-1',
    );
    expect(screen.queryByRole('link', { name: 'Emitir nota crédito' })).toBeNull();
    expect(screen.getByRole('heading', { name: 'Proveedor' })).toBeTruthy();
    expect(screen.getByText('CUDS (código único del documento soporte)')).toBeTruthy();
    expect(screen.getByText('Correo al proveedor')).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Reenviar correo al proveedor' })).toBeTruthy();
  });

  // A row without `kind` (as the API sent it before 91adc38) is named by its document type.
  it('offers no adjustment note on an adjustment note, even without kind', async () => {
    const { http } = await renderDocumentsRoute('/documentos/nds-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/nds-1'))).flush({
      ...DETAIL,
      id: 'nds-1',
      full_number: 'NDS1',
      kind: null,
      document_type_id: 13,
      status: 'Accepted',
    });

    expect(
      await screen.findByRole('heading', { level: 1, name: /Nota de ajuste DS NDS1/ }),
    ).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Emitir nota de ajuste' })).toBeNull();
  });

  it('shows an error with retry when the document cannot be loaded', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush(
      { code: 'document.not_found' },
      { status: 404, statusText: 'Not Found' },
    );

    expect(await screen.findByText('No se pudo cargar el documento')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Accepted',
    });
    expect(await screen.findByText('Aceptado')).toBeTruthy();
  });
});

describe('DocumentDetailPage RADIAN events', { timeout: 15_000 }, () => {
  const EVENTS = '/api/v1/documents/doc-1/events';
  const isEvents = (request: { method: string; url: string }) =>
    request.method === 'GET' && request.url === EVENTS;
  const isSend = (request: { method: string; url: string }) =>
    request.method === 'POST' && request.url === EVENTS;
  const TACIT = {
    id: 'ev-34',
    event_code: '034',
    event_name: 'Aceptación Tácita',
    status: 'accepted',
    cude: 'f'.repeat(96),
    number: 'AT1',
    issued_at: '2026-11-25T15:00:00Z',
  };

  async function openAccepted(events: object[] = [], session = {}, detail: object = {}) {
    const route = await renderDocumentsRoute('/documentos/doc-1', session);
    (await waitFor(() => route.http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Accepted',
      ...detail,
    });
    (await waitFor(() => route.http.expectOne(isEvents))).flush({ data: events });
    await screen.findByRole('heading', { name: 'Eventos RADIAN' });
    return route;
  }

  const tacitButton = () =>
    screen.getByRole('button', { name: 'Aceptación tácita' }) as HTMLButtonElement;

  afterEach(() => {
    document.body.querySelectorAll('ui-confirm-dialog').forEach((host) => host.remove());
  });

  it('shows the events of an accepted invoice and offers the tacit acceptance', async () => {
    await openAccepted();

    expect(
      screen.getByText('La empresa no ha registrado eventos sobre esta factura.'),
    ).toBeTruthy();
    expect(tacitButton().disabled).toBe(false);
    expect(screen.getByRole('button', { name: 'Consultar en la DIAN' })).toBeTruthy();
  });

  it.each([1, '1'])(
    'disables the tacit acceptance of a cash invoice (payment form %s) and says why',
    async (paymentForm) => {
      await openAccepted([], {}, { payment_form_id: paymentForm });

      expect(tacitButton().disabled).toBe(true);
      expect(
        screen.getByText(
          'Los eventos RADIAN solo aplican a facturas a crédito. Esta factura es de contado, así que la DIAN los rechazaría.',
        ),
      ).toBeTruthy();
      expect(
        (screen.getByRole('button', { name: 'Consultar en la DIAN' }) as HTMLButtonElement)
          .disabled,
      ).toBe(false);
    },
  );

  it.each([2, null])(
    'offers the tacit acceptance on a credit or unknown payment form (%s)',
    async (paymentForm) => {
      await openAccepted([], {}, { payment_form_id: paymentForm });

      expect(tacitButton().disabled).toBe(false);
      expect(screen.queryByText(/Esta factura es de contado/)).toBeNull();
    },
  );

  it('has no RADIAN events on an invoice the DIAN has not accepted, nor on a note', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      status: 'Rejected',
    });
    await screen.findByText('Rechazado');
    expect(screen.queryByRole('heading', { name: 'Eventos RADIAN' })).toBeNull();
    http.expectNone(isEvents);
  });

  it('has no RADIAN events on an accepted credit note', async () => {
    const { http } = await renderDocumentsRoute('/documentos/doc-1');
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1'))).flush({
      ...DETAIL,
      kind: 'credit_note',
      status: 'Accepted',
    });
    await screen.findByRole('button', { name: 'Regenerar PDF' });
    expect(screen.queryByRole('button', { name: 'Aceptación tácita' })).toBeNull();
    http.expectNone(isEvents);
  });

  it('offers no tacit acceptance to a session that cannot issue', async () => {
    await openAccepted([], { scopes: ['documents:read'] });

    expect(screen.queryByRole('button', { name: 'Aceptación tácita' })).toBeNull();
  });

  it('offers the billing assistant the notes and the actions of an invoice but no RADIAN event', async () => {
    await openAccepted([], {
      roles: ['billing_assistant'],
      scopes: ['documents:read', 'invoices:write'],
    });

    expect(screen.getByRole('link', { name: 'Emitir nota crédito' })).toBeTruthy();
    expect(screen.getByRole('button', { name: 'Regenerar PDF' })).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Aceptación tácita' })).toBeNull();
  });

  it('does not offer the tacit acceptance twice', async () => {
    await openAccepted([TACIT]);

    expect(tacitButton().disabled).toBe(true);
    expect(screen.getByText('Ya está registrado.')).toBeTruthy();
    expect(screen.getByRole('list', { name: 'Historial de eventos RADIAN' }).textContent).toContain(
      'Aceptación tácita (034)',
    );
  });

  it('confirms and sends the tacit acceptance, shows the 422 of the API and reads the events again', async () => {
    const { http, toasts } = await openAccepted();

    fireEvent.click(tacitButton());
    const confirm = await screen.findByRole('alertdialog', {}, { timeout: 8000 });
    expect(within(confirm).getByText(/no se puede deshacer ni anular/)).toBeTruthy();
    fireEvent.click(within(confirm).getByRole('button', { name: 'Registrar en la DIAN' }));

    const send = await waitFor(() => http.expectOne(isSend));
    expect(send.request.body).toEqual({ event_code: '034' });
    const message =
      'La aceptación tácita (034) solo se puede registrar pasados 3 días hábiles desde el evento 032 (Recibo del bien y/o prestación del servicio): no antes del 2026-11-26, sin contar los festivos, que valida la DIAN.';
    send.flush(
      { code: 'radian.tacit_acceptance_too_early', message },
      { status: 422, statusText: 'Unprocessable Entity' },
    );

    await waitFor(() => expect(toasts.toasts().map((toast) => toast.text)).toEqual([message]));
    (await waitFor(() => http.expectOne(isEvents))).flush({ data: [] });
  });

  it('closes the tacit acceptance when the DIAN lists a claim of the buyer', async () => {
    const { http } = await openAccepted();

    fireEvent.click(screen.getByRole('button', { name: 'Consultar en la DIAN' }));
    (await waitFor(() => http.expectOne('/api/v1/documents/doc-1/dian-events'))).flush({
      success: true,
      message: 'Consulta de eventos generada con exito',
      cufe: 'cufe-123',
      events: [
        { dian_code: '030', description: 'Acuse de recibo', date: '2026-11-15' },
        { dian_code: '032', description: 'Recibo del bien', date: '2026-11-16' },
        { dian_code: '031', description: 'Reclamo', date: '2026-11-17' },
      ],
    });

    expect(await screen.findByText('Reclamo')).toBeTruthy();
    expect(tacitButton().disabled).toBe(true);
    expect(
      screen.getByText('No disponible: la factura ya tiene «Reclamo de la factura».'),
    ).toBeTruthy();
  });
});
