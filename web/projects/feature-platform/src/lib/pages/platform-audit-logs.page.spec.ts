import { HttpTestingController, TestRequest } from '@angular/common/http/testing';
import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import { stubOptimusDom } from '../testing/optimus-testing';
import { expectRequest, problem, renderPlatformRoute } from '../testing/platform-testing';

const LIST_URL = '/api/v1/platform/audit-logs';
const isList = (request: { method: string; url: string }) =>
  request.method === 'GET' && request.url === LIST_URL;

const UPDATED = {
  id: 42,
  created_at: '2026-01-14T20:30:00Z',
  company_id: 'c-1',
  company_name: 'Acme SAS',
  company_nit: '900123456',
  company_dv: '7',
  actor_type: 'user',
  actor_id: 'u-1',
  action: 'company.updated',
  entity_type: 'Company',
  entity_id: 'c-1',
  correlation_id: 'corr-1',
  ip: '203.0.113.7',
  user_agent: 'Mozilla/5.0',
  changes: { business_name: { old: 'Acme', new: 'Acme SAS' }, PinCipher: '***' },
};
const PLAN_CREATED = {
  id: 41,
  created_at: '2026-01-14T15:00:00Z',
  company_id: null,
  company_name: null,
  company_nit: null,
  company_dv: null,
  actor_type: 'platform',
  actor_id: null,
  action: 'plan.created',
  entity_type: 'Plan',
  entity_id: '7',
  correlation_id: null,
  ip: null,
  user_agent: null,
  changes: null,
};

async function respond(
  http: HttpTestingController,
  items: object[],
  nextCursor: string | null = null,
): Promise<TestRequest> {
  const request = await expectRequest(http, isList);
  request.flush({ items, next_cursor: nextCursor });
  return request;
}

const table = () => screen.findByRole('table', { name: 'Registros de auditoría' });

const rowsOf = async () =>
  within(await table())
    .getAllByRole('row')
    .slice(1)
    .map((row) =>
      within(row)
        .getAllByRole('cell')
        .map((cell) => cell.textContent?.replace(/\s+/g, ' ').trim()),
    );

beforeAll(stubOptimusDom);

describe('PlatformAuditLogsPage', () => {
  it('lists the logs newest first with their company, actor, action and entity', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs');
    const request = await respond(http, [UPDATED, PLAN_CREATED]);

    expect(request.request.params.keys()).toEqual(['limit']);
    expect(request.request.params.get('limit')).toBe('20');
    await screen.findByRole('heading', { level: 1, name: 'Registros de auditoría' });
    const rows = await rowsOf();
    // The name and the NIT (and the entity type and its id) are two lines of one cell.
    expect(rows[0]!.slice(1, 5)).toEqual([
      'Acme SAS900123456-7',
      'Usuario del panel',
      // The Spanish label of a known action, with its name below it (two lines of one cell).
      'Datos de la empresa actualizadoscompany.updated',
      'Companyc-1',
    ]);
    expect(rows[1]!.slice(1, 5)).toEqual([
      'Sin empresa',
      'Plataforma',
      'Plan creadoplan.created',
      'Plan7',
    ]);
    // 20:30 UTC is 15:30 in Colombia.
    expect(rows[0]![0]).toMatch(/14\/01\/2026.*3:30:00/);
    http.verify();
  });

  it('sends the filters of the URL to the API and shows them in the form', async () => {
    const { http } = await renderPlatformRoute(
      '/plataforma/logs?empresa=900123456&accion=company.updated&entidad=Company&actor=api_key&desde=2026-01-10&hasta=2026-01-12',
    );
    const request = await respond(http, [UPDATED]);

    const params = request.request.params;
    expect(params.get('company_nit')).toBe('900123456');
    expect(params.get('action')).toBe('company.updated');
    expect(params.get('entity_type')).toBe('Company');
    expect(params.get('actor_type')).toBe('api_key');
    expect(params.get('from')).toBe('2026-01-10');
    expect(params.get('to')).toBe('2026-01-12');
    await table();
    expect(screen.getByRole('searchbox', { name: /NIT de la empresa/ })).toHaveProperty(
      'value',
      '900123456',
    );
    expect(screen.getByRole('searchbox', { name: /^Acción/ })).toHaveProperty(
      'value',
      'company.updated',
    );
    expect(screen.getByRole('combobox', { name: 'Actor' }).textContent?.trim()).toBe(
      'Llave de API',
    );
  });

  it('puts the applied filters in the URL, which brings the first page again', async () => {
    const { http, router } = await renderPlatformRoute('/plataforma/logs');
    await respond(http, [UPDATED], 'next-1');
    await table();

    fireEvent.input(screen.getByRole('searchbox', { name: /NIT de la empresa/ }), {
      target: { value: '900123456' },
    });
    fireEvent.input(screen.getByRole('searchbox', { name: /Tipo de entidad/ }), {
      target: { value: ' Company ' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Aplicar filtros' }));

    await waitFor(() =>
      expect(router.url).toBe('/plataforma/logs?empresa=900123456&entidad=Company'),
    );
    const request = await respond(http, []);
    expect(request.request.params.get('company_nit')).toBe('900123456');
    expect(request.request.params.get('entity_type')).toBe('Company');
    expect(request.request.params.has('cursor')).toBe(false);
    expect(await screen.findByText('Ningún registro coincide con los filtros')).toBeTruthy();

    fireEvent.click(screen.getByRole('button', { name: 'Limpiar' }));
    await waitFor(() => expect(router.url).toBe('/plataforma/logs'));
    expect((await respond(http, [])).request.params.keys()).toEqual(['limit']);
  });

  it('pages forward with the cursor and back to the first page', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs?actor=user');
    await respond(http, [UPDATED], 'next-1');
    await table();

    fireEvent.click(screen.getByRole('button', { name: 'Siguiente' }));
    const second = await respond(http, [PLAN_CREATED]);
    expect(second.request.params.get('cursor')).toBe('next-1');
    expect(second.request.params.get('actor_type')).toBe('user');
    await screen.findByText('plan.created');

    fireEvent.click(screen.getByRole('button', { name: 'Anterior' }));
    const first = await respond(http, [UPDATED], 'next-1');
    expect(first.request.params.has('cursor')).toBe(false);
    await screen.findByText('company.updated');
  });

  it('opens the detail of a log with its stored changes', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs');
    await respond(http, [UPDATED, PLAN_CREATED]);
    await table();

    fireEvent.click(
      screen.getByRole('button', { name: /Ver el detalle de Datos de la empresa actualizados/ }),
    );

    const dialog = await screen.findByRole('dialog', { name: 'Registro 42' });
    expect(within(dialog).getByText('Datos de la empresa actualizados')).toBeTruthy();
    expect(within(dialog).getByText('company.updated')).toBeTruthy();
    expect(within(dialog).getByText('corr-1')).toBeTruthy();
    expect(within(dialog).getByText('203.0.113.7')).toBeTruthy();
    expect(within(dialog).getByText('Mozilla/5.0')).toBeTruthy();
    const changes = within(dialog).getByRole('region', { name: 'Cambios guardados' });
    expect(changes.getAttribute('tabindex')).toBe('0');
    expect(JSON.parse(changes.textContent ?? '')).toEqual(UPDATED.changes);
    expect(within(dialog).getByText(/se muestran como \*\*\*/)).toBeTruthy();
  });

  it('shows an action without a Spanish label by its name', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs');
    await respond(http, [{ ...PLAN_CREATED, id: 40, action: 'billing.something_new' }]);

    const rows = await rowsOf();
    expect(rows[0]![3]).toBe('billing.something_new');
    fireEvent.click(
      screen.getByRole('button', { name: /Ver el detalle de billing\.something_new/ }),
    );
    const dialog = await screen.findByRole('dialog', { name: 'Registro 40' });
    expect(within(dialog).getByText('billing.something_new')).toBeTruthy();
  });

  it('says so when a log has no changes', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs');
    await respond(http, [PLAN_CREATED]);
    await table();

    fireEvent.click(screen.getByRole('button', { name: /Ver el detalle de Plan creado/ }));

    const dialog = await screen.findByRole('dialog', { name: 'Registro 41' });
    expect(within(dialog).getByText('Este registro no guardó cambios.')).toBeTruthy();
    expect(within(dialog).queryByRole('region')).toBeNull();
  });

  it('shows the error state and asks again on retry', async () => {
    const { http } = await renderPlatformRoute('/plataforma/logs?accion=company.updated');
    const failed = problem(500, 'server.error', 'Falló');
    (await expectRequest(http, isList)).flush(failed.body, failed.options);

    expect(await screen.findByText('No se pudieron cargar los registros')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    const again = await respond(http, [UPDATED]);
    expect(again.request.params.get('action')).toBe('company.updated');
    await screen.findByText('Acme SAS');
  });
});
