import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import { pickOption, stubOptimusDom } from '../testing/optimus-testing';
import { expectRequest, problem, renderPlatformRoute } from '../testing/platform-testing';

beforeAll(stubOptimusDom);

const isList = (request: { url: string; method: string }) =>
  request.method === 'GET' && request.url === '/api/v1/plans';

export const PLANS = [
  {
    id: 1,
    name: 'Pyme 300',
    period: 1,
    qty_docs_invoice: 300,
    qty_docs_payroll: 0,
    qty_docs_radian: 0,
    qty_docs_ds: 10,
    state: true,
    observations: null,
  },
  {
    id: 2,
    name: 'Anual 5000',
    period: '2',
    qty_docs_invoice: '5000',
    qty_docs_payroll: '0',
    qty_docs_radian: '0',
    qty_docs_ds: '0',
    state: false,
    observations: 'Solo para clientes antiguos',
  },
];

describe('PlatformPlansPage', () => {
  it('lists the plans of the platform', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');

    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    const table = await screen.findByRole('table', { name: 'Planes' });
    expect(await within(table).findByText('Pyme 300')).toBeTruthy();
    expect(within(table).getByText('Mensual')).toBeTruthy();
    expect(within(table).getByText('Anual')).toBeTruthy();
    expect(within(table).getByText('Inactivo')).toBeTruthy();
    expect(
      within(table)
        .getByRole('link', { name: 'Ver las empresas del plan Pyme 300' })
        .getAttribute('href'),
    ).toBe('/plataforma/planes/1');
  });

  it('creates a plan without asking for an id: the API assigns it', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    fireEvent.click(await screen.findByRole('button', { name: 'Nuevo plan' }));
    const dialog = await screen.findByRole('dialog', { name: 'Nuevo plan' });
    expect(within(dialog).queryByLabelText(/Id del plan/)).toBeNull();
    fireEvent.input(within(dialog).getByLabelText(/^Nombre/), { target: { value: 'Micro 50' } });
    const period = within(dialog).getByRole('combobox', { name: /^Periodo/ });
    expect(period.textContent?.trim()).toBe('Mensual');
    await pickOption(period, 'Paquete');
    fireEvent.input(within(dialog).getByLabelText('Facturas y notas'), {
      target: { value: '50' },
    });
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    const save = await expectRequest(
      http,
      (request) => request.method === 'POST' && request.url === '/api/v1/plans',
    );
    expect(save.request.body).toEqual({
      name: 'Micro 50',
      period: 3,
      families: ['invoice', 'payroll', 'events', 'support_document'],
      qty_docs_invoice: 50,
      qty_docs_payroll: null,
      qty_docs_radian: null,
      qty_docs_ds: null,
      state: true,
      observations: null,
    });
    save.flush(
      { success: true, plan: { id: 3, name: 'Micro 50' } },
      { status: 201, statusText: 'Created' },
    );

    await expectRequest(http, isList);
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
  });

  it('explains every plan field with a placeholder and a tooltip', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    fireEvent.click(await screen.findByRole('button', { name: 'Nuevo plan' }));
    const dialog = await screen.findByRole('dialog', { name: 'Nuevo plan' });

    const name = within(dialog).getByLabelText(/^Nombre/) as HTMLInputElement;
    const invoices = within(dialog).getByLabelText('Facturas y notas') as HTMLInputElement;
    expect(name.placeholder).toBe('Por ejemplo, Mensual 100');
    expect(invoices.placeholder).toBe('Por ejemplo, 100');
    const help = document.getElementById(
      (invoices.getAttribute('aria-describedby') ?? '').split(' ')[0]!,
    );
    expect(help?.getAttribute('role')).toBe('tooltip');
    expect(help?.textContent).toContain('en cada periodo del plan');
    expect(help?.textContent).toContain('0 = no puede emitir facturas ni notas');
    expect(
      within(dialog).getByText(/0 = la empresa no puede emitir documentos de esa familia/),
    ).toBeTruthy();
    expect(within(dialog).getAllByRole('tooltip', { hidden: true }).length).toBe(9);
  });

  it('edits a plan and shows a repeated name next to the field', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    fireEvent.click(await screen.findByRole('button', { name: 'Editar el plan Anual 5000' }));
    const dialog = await screen.findByRole('dialog', { name: 'Editar el plan Anual 5000' });
    const id = within(dialog).getByLabelText(/Id del plan/) as HTMLInputElement;
    expect(id.value).toBe('2');
    expect(id.readOnly).toBe(true);
    expect(
      within(dialog)
        .getByRole('combobox', { name: /^Periodo/ })
        .textContent?.trim(),
    ).toBe('Anual');
    expect((within(dialog).getByLabelText('Plan activo') as HTMLInputElement).checked).toBe(false);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    const save = await expectRequest(http, '/api/v1/plans/2');
    expect(save.request.method).toBe('PUT');
    expect(save.request.body).toMatchObject({ id: 2, name: 'Anual 5000', state: false });
    const { body, options } = problem(422, 'validation.failed', 'Datos no válidos.', {
      name: ['El nombre ya existe.'],
    });
    save.flush(body, options);

    expect(await within(dialog).findByText('El nombre ya existe.')).toBeTruthy();
  });

  it('sells a plan by packages: the health-sector invoice with its quota and without the support document', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    fireEvent.click(await screen.findByRole('button', { name: 'Nuevo plan' }));
    const dialog = await screen.findByRole('dialog', { name: 'Nuevo plan' });
    fireEvent.input(within(dialog).getByLabelText(/^Nombre/), { target: { value: 'IPS 500' } });
    expect(within(dialog).queryByLabelText('Factura del sector salud')).toBeNull();
    fireEvent.click(within(dialog).getByLabelText('Incluye factura del sector salud'));
    fireEvent.click(within(dialog).getByLabelText('Incluye documento soporte'));
    expect(within(dialog).queryByLabelText('Documento soporte')).toBeNull();
    fireEvent.input(await within(dialog).findByLabelText('Factura del sector salud'), {
      target: { value: '500' },
    });
    for (const label of ['Facturas y notas', 'Nómina electrónica', 'Eventos RADIAN']) {
      fireEvent.input(within(dialog).getByLabelText(label), { target: { value: '0' } });
    }
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    const save = await expectRequest(
      http,
      (request) => request.method === 'POST' && request.url === '/api/v1/plans',
    );
    expect(save.request.body).toMatchObject({
      name: 'IPS 500',
      families: ['invoice', 'payroll', 'events', 'health_invoice'],
      qty_docs_invoice: 0,
      qty_docs_ds: 0,
      qty_docs_health: 500,
    });
  });

  it('does not save a plan without families and says why', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({ success: true, data: PLANS });

    fireEvent.click(await screen.findByRole('button', { name: 'Nuevo plan' }));
    const dialog = await screen.findByRole('dialog', { name: 'Nuevo plan' });
    for (const label of [
      'facturas y notas',
      'nómina electrónica',
      'eventos RADIAN',
      'documento soporte',
    ]) {
      fireEvent.click(within(dialog).getByLabelText(`Incluye ${label}`));
    }
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    expect(
      await within(dialog).findByText(/Marque al menos una familia de documentos/),
    ).toBeTruthy();
    http.expectNone((request) => request.method === 'POST');
  });

  it('shows the packages of each plan and edits them', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes');
    (await expectRequest(http, isList)).flush({
      success: true,
      data: [
        {
          ...PLANS[0],
          id: 7,
          name: 'IPS 500',
          qty_docs_health: 500,
          families: ['invoice', 'health_invoice'],
        },
      ],
    });

    const table = await screen.findByRole('table', { name: 'Planes' });
    expect(await within(table).findByText('500')).toBeTruthy();
    expect(within(table).getAllByText('No incluido')).toHaveLength(3);
    fireEvent.click(screen.getByRole('button', { name: 'Editar el plan IPS 500' }));
    const dialog = await screen.findByRole('dialog', { name: 'Editar el plan IPS 500' });
    const health = within(dialog).getByLabelText(
      'Incluye factura del sector salud',
    ) as HTMLInputElement;
    expect(health.checked).toBe(true);
    expect(
      (within(dialog).getByLabelText('Factura del sector salud') as HTMLInputElement).value,
    ).toBe('500');
    expect(
      (within(dialog).getByLabelText('Incluye documento soporte') as HTMLInputElement).checked,
    ).toBe(false);
    fireEvent.click(within(dialog).getByRole('button', { name: 'Guardar' }));

    const save = await expectRequest(http, '/api/v1/plans/7');
    expect(save.request.body).toMatchObject({
      id: 7,
      families: ['invoice', 'health_invoice'],
      qty_docs_invoice: 300,
      qty_docs_payroll: 0,
      qty_docs_ds: 0,
      qty_docs_health: 500,
    });
  });

  it('keeps an administrator with an active company out', async () => {
    const { http } = await renderPlatformRoute('/plataforma/planes', { scopes: [] });

    expect(await screen.findByText('stub')).toBeTruthy();
    http.expectNone('/api/v1/plans');
  });
});
