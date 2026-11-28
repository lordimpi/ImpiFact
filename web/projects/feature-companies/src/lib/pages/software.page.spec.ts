import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import {
  COMPANY_PATH,
  EMPTY_READINESS,
  ENVIRONMENTS,
  INVOICE_SOFTWARE,
  expectRequest,
  problem,
  renderCompaniesRoute,
  respond,
} from '../testing/companies-testing';

const URL = `${COMPANY_PATH}/software`;
const isSave = (request: { method: string; url: string }) =>
  request.method === 'PUT' && request.url === URL;
const field = (label: RegExp) => screen.getByLabelText(label) as HTMLInputElement;
const type = (label: RegExp, value: string) => fireEvent.input(field(label), { target: { value } });
const save = () => fireEvent.click(screen.getByRole('button', { name: 'Guardar' }));
const cells = (table: HTMLElement) =>
  within(table)
    .getAllByRole('cell')
    .map((cell) => cell.textContent?.trim());

async function open(software: object[] = []) {
  const rendered = await renderCompaniesRoute('/empresas/company-1/software');
  await screen.findByRole('heading', { level: 2, name: 'Software' });
  await respond(rendered.http, URL, { software });
  await respond(rendered.http, `${COMPANY_PATH}/environments`, { environments: ENVIRONMENTS });
  return rendered;
}

describe('SoftwarePage', () => {
  // The first test of the file pays the cold render of the route and of the Optimus controls (about 3 s alone,
  // more while the other files of the project run in parallel).
  it('writes the PIN in a password field', async () => {
    await open();

    expect(field(/^PIN del software/).type).toBe('password');
    // The PIN placeholder describes the value; it is never a PIN that could look real.
    expect(field(/^PIN del software/).placeholder).toBe('PIN de cinco dígitos');
    expect(field(/^Identificador del software/).placeholder).toBe(
      'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
    );
    expect(field(/^Identificador del set de pruebas \(TestSetId\)/).placeholder).toBe(
      'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
    );
    expect(await screen.findByText('La empresa aún no tiene software registrado.')).toBeTruthy();
  });

  it('shows the saved software without its PIN and keeps the PIN when it is left empty', async () => {
    const { http } = await open([INVOICE_SOFTWARE]);

    const table = await screen.findByRole('table', { name: 'Software registrado' });
    expect(cells(table)).toEqual([
      'Factura electrónica y notas',
      'Habilitación (pruebas)',
      'soft-123',
      'set-abc',
      'PIN configurado',
    ]);
    await waitFor(() => expect(field(/^Identificador del software/).value).toBe('soft-123'));
    expect(field(/^Identificador del set de pruebas \(TestSetId\)/).value).toBe('set-abc');
    expect(field(/^PIN del software/).value).toBe('');
    expect(field(/^PIN del software/).getAttribute('aria-required')).not.toBe('true');
    expect(screen.getByText(/Déjelo vacío para conservar el PIN guardado/)).toBeTruthy();

    type(/^Identificador del set de pruebas \(TestSetId\)/, 'set-new');
    save();

    const request = await expectRequest(http, isSave);
    expect(request.request.body).toEqual({ test_set_id: 'set-new' });
    request.flush({ success: true, software: [{ ...INVOICE_SOFTWARE, test_set_id: 'set-new' }] });
    await respond(http, URL, { software: [{ ...INVOICE_SOFTWARE, test_set_id: 'set-new' }] });
    await respond(http, `${COMPANY_PATH}/setup-status`, EMPTY_READINESS);
  });

  it('asks for the PIN again when the identifier changes', async () => {
    const { http } = await open([INVOICE_SOFTWARE]);
    await waitFor(() => expect(field(/^Identificador del software/).value).toBe('soft-123'));

    type(/^Identificador del software/, 'soft-999');
    save();

    expect(await screen.findByText('Este campo es obligatorio.')).toBeTruthy();
    http.expectNone(isSave);
  });

  it('checks the PIN format before calling the API', async () => {
    const { http } = await open();
    type(/^Identificador del software/, 'soft-123');
    type(/^PIN del software/, '12');

    save();

    expect(await screen.findByText('El PIN tiene 5 dígitos.')).toBeTruthy();
    http.expectNone(isSave);
  });

  it('saves the software, forgets the PIN and lists what the API reads back', async () => {
    const { http } = await open();
    type(/^Identificador del software/, 'soft-123');
    type(/^PIN del software/, '12345');
    type(/^Identificador del set de pruebas \(TestSetId\)/, 'set-abc');

    save();
    const request = await expectRequest(http, isSave);
    expect(request.request.body).toEqual({ id: 'soft-123', pin: '12345', test_set_id: 'set-abc' });
    // La respuesta del guardado no trae `has_pin`; la lectura siguiente sí.
    const saved = { ...INVOICE_SOFTWARE } as Partial<typeof INVOICE_SOFTWARE>;
    delete saved.has_pin;
    request.flush({ success: true, software: [saved] });
    await respond(http, URL, { software: [INVOICE_SOFTWARE] });

    const table = await screen.findByRole('table', { name: 'Software registrado' });
    expect(cells(table)).toContain('PIN configurado');
    expect(field(/^PIN del software/).value).toBe('');
    expect(field(/^Identificador del software/).value).toBe('soft-123');
  });

  it('shows the server field errors next to their fields', async () => {
    const { http } = await open();
    type(/^Identificador del software/, 'soft-123');
    type(/^PIN del software/, '12345');

    save();
    const error = problem(422, 'validation.failed', 'Los datos no son válidos.', {
      id: ['El campo id no debe ser mayor que 64 caracteres.'],
    });
    (await expectRequest(http, isSave)).flush(error.body, error.options);

    expect(
      await screen.findByText('El campo id no debe ser mayor que 64 caracteres.'),
    ).toBeTruthy();
    expect(field(/^PIN del software/).value).toBe('');
  });

  describe('support document software', () => {
    const SUPPORT_SOFTWARE = {
      document_kind: 4,
      type_environment_id: 2,
      identifier: 'sd-123',
      url: 'https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc',
      test_set_id: null,
      has_pin: true,
    };
    const saveSupport = () =>
      fireEvent.click(
        screen.getByRole('button', { name: 'Guardar el software del documento soporte' }),
      );

    it('writes its PIN in a password field with example placeholders', async () => {
      await open();

      const card = screen.getByRole('heading', { name: 'Software del documento soporte' });
      expect(card).toBeTruthy();
      expect(field(/^PIN \(documento soporte\)/).type).toBe('password');
      expect(field(/^PIN \(documento soporte\)/).placeholder).toBe('PIN de cinco dígitos');
      expect(field(/^Identificador \(documento soporte\)/).placeholder).toBe(
        'a1b2c3d4-e5f6-7890-abcd-ef1234567890',
      );
      // The PIN field has the show/hide toggle of the panel (uiPasswordToggle).
      expect(
        field(/^PIN \(documento soporte\)/).parentElement?.querySelector('button[aria-pressed]'),
      ).toBeTruthy();
    });

    it('saves the identifier and PIN in the support document fields and forgets the PIN', async () => {
      const { http } = await open();
      type(/^Identificador \(documento soporte\)/, 'sd-123');
      type(/^PIN \(documento soporte\)/, '54321');

      saveSupport();
      const request = await expectRequest(http, isSave);
      expect(request.request.body).toEqual({
        idsupportdocument: 'sd-123',
        pinsupportdocument: '54321',
      });
      request.flush({ success: true, software: [SUPPORT_SOFTWARE] });
      await respond(http, URL, { software: [SUPPORT_SOFTWARE] });

      const table = await screen.findByRole('table', { name: 'Software registrado' });
      expect(cells(table)).toEqual([
        'Documento soporte',
        'Habilitación (pruebas)',
        'sd-123',
        '',
        'PIN configurado',
      ]);
      expect(field(/^PIN \(documento soporte\)/).value).toBe('');
      // The invoice software form is untouched.
      expect(field(/^Identificador del software/).value).toBe('');
    });

    it('keeps the saved PIN when it is left empty and asks for it with another identifier', async () => {
      const { http } = await open([INVOICE_SOFTWARE, SUPPORT_SOFTWARE]);
      await waitFor(() =>
        expect(field(/^Identificador \(documento soporte\)/).value).toBe('sd-123'),
      );
      expect(field(/^Identificador del software/).value).toBe('soft-123');
      expect(field(/^PIN \(documento soporte\)/).getAttribute('aria-required')).not.toBe('true');

      type(/^Identificador \(documento soporte\)/, 'sd-999');
      saveSupport();

      expect(await screen.findByText('Este campo es obligatorio.')).toBeTruthy();
      http.expectNone(isSave);
    });

    it('has its own test set id field, like the invoice one', async () => {
      await open([INVOICE_SOFTWARE, { ...SUPPORT_SOFTWARE, test_set_id: 'sd-set' }]);

      const testSet = field(/^Identificador del set de pruebas \(documento soporte\)/);
      expect(testSet.placeholder).toBe('a1b2c3d4-e5f6-7890-abcd-ef1234567890');
      expect(
        screen.getByText(/Lo da la DIAN al asociar el software de documento soporte/),
      ).toBeTruthy();
      await waitFor(() => expect(testSet.value).toBe('sd-set'));
      expect(field(/^Identificador del set de pruebas \(TestSetId\)/).value).toBe('set-abc');
    });

    it('saves the support document test set id with its software', async () => {
      const { http } = await open();
      type(/^Identificador \(documento soporte\)/, 'sd-123');
      type(/^PIN \(documento soporte\)/, '54321');
      type(/^Identificador del set de pruebas \(documento soporte\)/, ' sd-set ');

      saveSupport();
      const request = await expectRequest(http, isSave);
      expect(request.request.body).toEqual({
        idsupportdocument: 'sd-123',
        pinsupportdocument: '54321',
        test_set_id_support_document: 'sd-set',
      });
      request.flush({ success: true, software: [{ ...SUPPORT_SOFTWARE, test_set_id: 'sd-set' }] });
      await respond(http, URL, { software: [{ ...SUPPORT_SOFTWARE, test_set_id: 'sd-set' }] });

      const table = await screen.findByRole('table', { name: 'Software registrado' });
      expect(cells(table)).toEqual([
        'Documento soporte',
        'Habilitación (pruebas)',
        'sd-123',
        'sd-set',
        'PIN configurado',
      ]);
    });

    it('saves only the test set id when the saved PIN is kept', async () => {
      const { http } = await open([SUPPORT_SOFTWARE]);
      await waitFor(() =>
        expect(field(/^Identificador \(documento soporte\)/).value).toBe('sd-123'),
      );
      type(/^Identificador del set de pruebas \(documento soporte\)/, 'sd-set');

      saveSupport();
      const request = await expectRequest(http, isSave);
      expect(request.request.body).toEqual({ test_set_id_support_document: 'sd-set' });
      request.flush({ success: true, software: [{ ...SUPPORT_SOFTWARE, test_set_id: 'sd-set' }] });
      await respond(http, URL, { software: [{ ...SUPPORT_SOFTWARE, test_set_id: 'sd-set' }] });
      const table = await screen.findByRole('table', { name: 'Software registrado' });
      await waitFor(() => expect(cells(table)[3]).toBe('sd-set'));
    });

    it('checks the length of the support document test set id before calling the API', async () => {
      const { http } = await open([SUPPORT_SOFTWARE]);
      type(/^Identificador del set de pruebas \(documento soporte\)/, 'a'.repeat(65));

      saveSupport();

      expect(await screen.findByText('Escriba como máximo 64 caracteres.')).toBeTruthy();
      http.expectNone(isSave);
    });

    it('checks the PIN format before calling the API', async () => {
      const { http } = await open();
      type(/^Identificador \(documento soporte\)/, 'sd-123');
      type(/^PIN \(documento soporte\)/, '12');

      saveSupport();

      expect(await screen.findByText('El PIN tiene 5 dígitos.')).toBeTruthy();
      http.expectNone(isSave);
    });
  });

  it('explains when the software could not be read', async () => {
    const { http } = await renderCompaniesRoute('/empresas/company-1/software');
    const error = problem(503, 'unavailable', 'No disponible.');
    (await expectRequest(http, (request) => request.method === 'GET' && request.url === URL)).flush(
      error.body,
      error.options,
    );

    expect(await screen.findByText('No se pudo consultar el software guardado.')).toBeTruthy();
  });
});
