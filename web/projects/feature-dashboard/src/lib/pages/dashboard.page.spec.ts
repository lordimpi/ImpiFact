import { SKIP_ERROR_TOAST } from '@impifact/core';
import { fireEvent, screen, within } from '@testing-library/angular';
import { expectRequest, problem, renderDashboardRoute } from '../testing/dashboard-testing';

const SUMMARY_URL = '/api/v1/dashboard/summary';

/** Los 12 meses del más antiguo al actual, como los devuelve el Api; `totals` cambia algunos. */
function months(totals: Record<string, number> = {}) {
  return Array.from({ length: 12 }, (_, index) => {
    const date = new Date(Date.UTC(2025, 11 + index, 1));
    const month = date.toISOString().slice(0, 7);
    const total = totals[month] ?? 0;
    return { month, invoice: total, credit_note: 0, debit_note: 0, other: 0, total };
  });
}

const SUMMARY = {
  generated_at: '2026-11-17T15:00:00Z',
  current_month: {
    month: '2026-11',
    total: 42,
    by_status: [
      { status: 'Accepted', count: 40 },
      { status: 'Rejected', count: 2 },
    ],
  },
  months: months({ '2026-10': 55, '2026-11': 42 }),
  plan: {
    name: 'Pyme 300',
    period: 'monthly',
    is_active: true,
    expired: false,
    starts_at: '2026-11-01T05:00:00Z',
    period_end: '2026-12-01T04:59:59Z',
    quotas: [{ kind: 'invoice', used: 270, limit: 300, remaining: 30 }],
  },
  certificate: {
    name: 'ACME SAS',
    not_after: '2026-12-05T04:59:59Z',
    days_left: 17,
    expired: false,
  },
  resolutions: [
    {
      id: 'r-1',
      document_type_id: 1,
      kind: 'invoice',
      prefix: 'SETP',
      resolution_number: '18760000001',
      range_from: 1,
      range_to: 1000,
      next_number: 960,
      remaining_numbers: 41,
      valid_to: '2027-06-30',
      days_left: 225,
      numbers_low: true,
      expiring: false,
      expired: false,
    },
  ],
};

describe('DashboardPage', () => {
  it('renders the summary cards from the server', async () => {
    const { http } = await renderDashboardRoute('/');

    const request = await expectRequest(http, SUMMARY_URL);
    expect(request.request.context.get(SKIP_ERROR_TOAST)).toBe(true);
    request.flush(SUMMARY);

    expect(await screen.findByRole('heading', { level: 1, name: 'Tablero' })).toBeTruthy();
    const month = screen.getByRole('region', { name: 'Documentos de noviembre de 2026' });
    expect(within(month).getByText('42')).toBeTruthy();
    expect(within(month).getByText('Aceptado')).toBeTruthy();
    expect(within(month).getByText('Rechazado')).toBeTruthy();

    const chart = screen.getByRole('img', {
      name: /El mes con más documentos fue oct\.? 2026, con 55/,
    });
    expect(chart.querySelectorAll('.chart-bar')).toHaveLength(12);
    expect(screen.getByRole('table', { name: 'Documentos por mes' })).toBeTruthy();

    const meter = screen.getByRole('meter', { name: 'Facturas y notas' });
    expect(meter.getAttribute('aria-valuetext')).toBe('270 de 300 usados, quedan 30');
    expect(screen.getByText('El periodo termina el 30 de noviembre de 2026.')).toBeTruthy();

    expect(screen.getByText('Vence en 17 días (4 de diciembre de 2026).')).toBeTruthy();
    const resolutions = screen.getByRole('region', { name: 'Resoluciones por agotarse' });
    expect(within(resolutions).getByText(/SETP/)).toBeTruthy();
    expect(within(resolutions).getByText('Quedan 41 números.')).toBeTruthy();
  });

  it('counts the support documents and their adjustment notes in each month', async () => {
    const { http } = await renderDashboardRoute('/');
    const withSupport = months({ '2026-11': 42 }).map((month) =>
      month.month === '2026-11'
        ? {
            ...month,
            invoice: 30,
            credit_note: 2,
            debit_note: 1,
            support_document: 6,
            support_document_adjustment_note: 1,
            other: 2,
          }
        : month,
    );
    (await expectRequest(http, SUMMARY_URL)).flush({
      ...SUMMARY,
      months: withSupport,
      resolutions: [
        {
          ...SUMMARY.resolutions[0],
          id: 'r-2',
          document_type_id: 13,
          kind: 'support_document_adjustment_note',
          prefix: 'NDS',
        },
      ],
    });

    const table = await screen.findByRole('table', { name: 'Documentos por mes' });
    const headers = within(table)
      .getAllByRole('columnheader')
      .map((cell) => cell.textContent?.trim());
    expect(headers).toEqual([
      'Mes',
      'Facturas',
      'Notas crédito',
      'Notas débito',
      'Documentos soporte',
      'Notas de ajuste DS',
      'Otros',
      'Total',
    ]);
    const november = within(table)
      .getByRole('rowheader', { name: /nov\.? 2026/ })
      .closest('tr')!;
    expect(
      within(november)
        .getAllByRole('cell')
        .map((cell) => cell.textContent?.trim()),
    ).toEqual(['30', '2', '1', '6', '1', '2', '42']);
    const bar = screen
      .getByRole('img', { name: /Documentos por mes/ })
      .querySelector('[title*="6 documentos soporte"]');
    expect(bar?.getAttribute('title')).toContain('1 notas de ajuste DS');
    const resolutions = screen.getByRole('region', { name: 'Resoluciones por agotarse' });
    expect(within(resolutions).getByText(/Nota de ajuste DS NDS/)).toBeTruthy();
  });

  it('names the quota of the health-sector invoice package', async () => {
    const { http } = await renderDashboardRoute('/');
    (await expectRequest(http, SUMMARY_URL)).flush({
      ...SUMMARY,
      plan: {
        ...SUMMARY.plan,
        families: ['invoice', 'health_invoice'],
        quotas: [{ kind: 'health_invoice', used: 1, limit: 50, remaining: 49 }],
      },
    });

    const meter = await screen.findByRole('meter', { name: 'Factura del sector salud' });
    expect(meter.getAttribute('aria-valuetext')).toBe('1 de 50 usados, quedan 49');
  });

  it('shows the empty states of a new company', async () => {
    const { http } = await renderDashboardRoute('/');
    (await expectRequest(http, SUMMARY_URL)).flush({
      ...SUMMARY,
      current_month: { month: '2026-11', total: 0, by_status: [] },
      months: months(),
      plan: null,
      certificate: null,
      resolutions: [],
    });

    expect(await screen.findByText('Aún no hay documentos este mes.')).toBeTruthy();
    expect(screen.getByText('No hay documentos en los últimos 12 meses.')).toBeTruthy();
    expect(screen.getByText('Su empresa no tiene un plan contratado.')).toBeTruthy();
    expect(screen.getByText(/No hay un certificado activo/)).toBeTruthy();
    expect(screen.getByText('Ninguna resolución está por agotarse.')).toBeTruthy();
  });

  it('shows the error state and retries', async () => {
    const { http } = await renderDashboardRoute('/');
    const { body, options } = problem(500, 'internal', 'Falla');
    (await expectRequest(http, SUMMARY_URL)).flush(body, options);

    expect(await screen.findByText('No se pudo cargar el tablero')).toBeTruthy();
    fireEvent.click(screen.getByRole('button', { name: 'Reintentar' }));
    (await expectRequest(http, SUMMARY_URL)).flush(SUMMARY);
    expect(await screen.findByText('Pyme 300')).toBeTruthy();
  });

  it.each([['admin'], ['billing_assistant'], ['accountant']])(
    'shows the dashboard to the %s of the company',
    async (role) => {
      const { http } = await renderDashboardRoute('/', { roles: [role] });
      (await expectRequest(http, SUMMARY_URL)).flush(SUMMARY);

      expect(await screen.findByText('Pyme 300')).toBeTruthy();
    },
  );

  it('offers the billing assistant to issue an invoice and the accountant only the plan', async () => {
    const empty = { ...SUMMARY, current_month: { month: '2026-11', total: 0, by_status: [] } };
    const assistant = await renderDashboardRoute('/', {
      roles: ['billing_assistant'],
      scopes: ['documents:read', 'invoices:write'],
    });
    (await expectRequest(assistant.http, SUMMARY_URL)).flush(empty);

    expect(await screen.findByRole('link', { name: 'Emitir una factura' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Ver el plan' })).toBeNull();
  });

  it('links the plan for the accountant, who issues nothing', async () => {
    const { http } = await renderDashboardRoute('/', {
      roles: ['accountant'],
      scopes: ['documents:read'],
    });
    (await expectRequest(http, SUMMARY_URL)).flush({
      ...SUMMARY,
      current_month: { month: '2026-11', total: 0, by_status: [] },
    });

    expect(await screen.findByRole('link', { name: 'Ver el plan' })).toBeTruthy();
    expect(screen.queryByRole('link', { name: 'Emitir una factura' })).toBeNull();
  });

  it('leaves the root route to the home page for other roles', async () => {
    const { http } = await renderDashboardRoute('/', { roles: ['customer'] });

    expect(await screen.findByText('stub')).toBeTruthy();
    http.expectNone(SUMMARY_URL);
  });
});
