import { screen, within } from '@testing-library/angular';
import { stubOptimusDom } from '../testing/optimus-testing';
import { expectRequest, renderPlatformRoute } from '../testing/platform-testing';

beforeAll(stubOptimusDom);

const isMonitoring = (request: { url: string; method: string }) =>
  request.method === 'GET' && request.url === '/api/v1/platform/monitoring';

const TIME = new Intl.DateTimeFormat('es-CO', { timeStyle: 'medium', timeZone: 'America/Bogota' });
const DATE_TIME = new Intl.DateTimeFormat('es-CO', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: 'America/Bogota',
});

export const MONITORING = {
  generated_at: '2026-11-28T15:04:05Z',
  dian: {
    status: 'degraded',
    window_minutes: 60,
    calls: 5,
    communication_failures: 3,
    last_answer_at: '2026-11-28T14:24:00Z',
    last_failure_at: null,
  },
  queue: {
    outbox: {
      pending: 7,
      processing: 1,
      done: 120,
      failed: 2,
      oldest_pending_at: '2026-11-28T13:34:05Z',
      oldest_pending_age_seconds: 5400,
    },
    documents: { sent: 2, unconfirmed: 1 },
    batches: { queued: 1, sent: 2 },
  },
  recent_errors: [
    {
      source: 'document',
      id: 'd-1',
      occurred_at: '2026-11-28T15:00:00Z',
      company_id: 'c-1',
      company_name: 'Acme SAS',
      company_nit: '900123456',
      type: 'rejected',
      message: 'Regla: FAU14, Rechazo: el valor a pagar no coincide.',
      document_number: 'SETP990001008',
    },
    {
      source: 'outbox',
      id: 'o-1',
      occurred_at: '2026-11-28T14:50:00Z',
      company_id: null,
      company_name: null,
      company_nit: null,
      type: 'SendNoticeEmail',
      message: 'SmtpException: timeout',
      document_number: null,
    },
    {
      source: 'outbox',
      id: 'o-2',
      occurred_at: '2026-11-28T14:40:00Z',
      company_id: 'c-2',
      company_name: 'Beta Ltda',
      company_nit: '800111222',
      type: 'SomethingNew',
      message: '',
      document_number: null,
    },
  ],
};

describe('PlatformMonitoringPage', () => {
  it('shows the DIAN status, the queue cards and the recent errors with their company', async () => {
    const { http } = await renderPlatformRoute('/plataforma/monitoreo');

    (await expectRequest(http, isMonitoring)).flush(MONITORING);

    expect(await screen.findByRole('heading', { name: 'Monitoreo', level: 1 })).toBeTruthy();
    expect(
      screen.getByText(
        `La información se actualiza sola cada minuto. Última actualización: ${TIME.format(new Date(MONITORING.generated_at))}`,
      ),
    ).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Estado de la DIAN' })).toBeTruthy();
    expect(screen.getByText('Con fallas')).toBeTruthy();
    expect(stat('Llamadas en la última hora')).toEqual(['5', '3 sin respuesta de la DIAN']);
    expect(stat('Última respuesta')).toEqual([TIME.format(new Date('2026-11-28T14:24:00Z'))]);
    expect(stat('Última falla')).toEqual(['Ninguna en la última hora']);
    expect(screen.getByRole('heading', { name: 'Cola de envíos' })).toBeTruthy();
    expect(stat('Tareas pendientes')).toEqual(['7', 'La más antigua espera hace 1 h 30 min']);
    expect(stat('Tareas en proceso')).toEqual(['1']);
    expect(stat('Tareas fallidas')).toEqual(['2', '120 terminadas']);
    expect(stat('Documentos esperando a la DIAN')).toEqual(['3', '2 enviados, 1 sin confirmar']);
    expect(stat('Lotes en cola')).toEqual(['3', '1 por enviar, 2 esperando respuesta']);

    const table = screen.getByRole('table', { name: 'Errores recientes' });
    const rows = within(table).getAllByRole('row').slice(1);
    expect(rows).toHaveLength(3);
    const first = cells(rows[0]!);
    expect([first[0], first[2], first[3]]).toEqual([
      spaces(DATE_TIME.format(new Date('2026-11-28T15:00:00Z'))),
      'Documento SETP990001008 rechazado por la DIAN',
      'Regla: FAU14, Rechazo: el valor a pagar no coincide.',
    ]);
    const company = within(rows[0]!).getAllByRole('cell')[1]!;
    expect(within(company).getByText('Acme SAS')).toBeTruthy();
    expect(within(company).getByText('NIT 900123456')).toBeTruthy();
    expect(cells(rows[1]!).slice(1)).toEqual([
      'Sistema',
      'Correo de aviso',
      'SmtpException: timeout',
    ]);
    expect(cells(rows[2]!).slice(2)).toEqual(['SomethingNew', 'Sin detalle']);
  });

  it('offers no reload or retry button', async () => {
    const { http } = await renderPlatformRoute('/plataforma/monitoreo');

    (await expectRequest(http, isMonitoring)).flush(MONITORING);

    await screen.findByText('Con fallas');
    expect(screen.queryByRole('button', { name: /Recargar|Reintentar|Actualizar/ })).toBeNull();
  });

  it('says so when the monitoring cannot load, without a retry button', async () => {
    const { http } = await renderPlatformRoute('/plataforma/monitoreo');

    (await expectRequest(http, isMonitoring)).flush(null, { status: 503, statusText: 'Error' });

    const alert = await screen.findByRole('alert');
    expect(alert.textContent).toContain('No se pudo cargar el monitoreo.');
    expect(alert.textContent).toContain('Se intentará de nuevo en un minuto');
    expect(screen.queryByRole('button')).toBeNull();
  });

  it('shows the unknown status and an empty table when nothing happened', async () => {
    const { http } = await renderPlatformRoute('/plataforma/monitoreo');

    (await expectRequest(http, isMonitoring)).flush({
      generated_at: MONITORING.generated_at,
      dian: { status: 'unknown', window_minutes: 60, calls: 0, communication_failures: 0 },
      queue: {
        outbox: { pending: 0, processing: 0, done: 0, failed: 0, oldest_pending_age_seconds: null },
        documents: { sent: 0, unconfirmed: 0 },
        batches: { queued: 0, sent: 0 },
      },
      recent_errors: [],
    });

    expect(await screen.findByText('Sin datos')).toBeTruthy();
    expect(stat('Tareas pendientes')).toEqual(['0', 'No hay tareas esperando']);
    expect(screen.getByText('No hay errores recientes.')).toBeTruthy();
  });
});

/** The value and the hints of the card with that label. */
function stat(label: string): string[] {
  const term = screen.getByText(label, { selector: 'dt' });
  return Array.from(term.parentElement!.querySelectorAll('dd')).map(
    (item) => item.textContent?.trim() ?? '',
  );
}

function cells(row: HTMLElement): string[] {
  return within(row)
    .getAllByRole('cell')
    .map((cell) => spaces(cell.textContent ?? ''));
}

/** Plain spaces: Intl puts no-break spaces around «a. m.». */
function spaces(text: string): string {
  return text.replace(/\s+/g, ' ').trim();
}
