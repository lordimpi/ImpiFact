import { Page, expect, test } from '@playwright/test';
import { seriousViolationsInBothThemes } from './support/axe';
import { signInAt } from './support/sign-in';

// Monitoreo de la plataforma (fase 7b, T2) contra la Api simulada: estado de la DIAN, cola de envíos y errores recientes.

const asPlatformAdmin = { companies: [], roles: ['platform_admin'], scopes: ['platform:*'] };

const MONITORING = {
  generated_at: '2026-11-28T15:04:05Z',
  dian: {
    status: 'ok',
    window_minutes: 60,
    calls: 12,
    communication_failures: 1,
    last_answer_at: '2026-11-28T15:03:00Z',
    last_failure_at: '2026-11-28T14:20:00Z',
  },
  queue: {
    outbox: {
      pending: 4,
      processing: 1,
      done: 230,
      failed: 2,
      oldest_pending_at: '2026-11-28T14:59:05Z',
      oldest_pending_age_seconds: 300,
    },
    documents: { sent: 3, unconfirmed: 1 },
    batches: { queued: 0, sent: 1 },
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
      message:
        'Regla: FAU14, Rechazo: el valor total a pagar no coincide con la suma de los valores de las líneas menos los anticipos.',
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
      message: 'SmtpException: Unable to connect to the remote server smtp.example.test:587',
      document_number: null,
    },
  ],
};

/** The monitoring answer of the mocked API; registered before signing in, so the first request already gets it. */
async function mockMonitoring(page: Page) {
  await page.route('**/api/v1/platform/monitoring', (route) => route.fulfill({ json: MONITORING }));
}

async function openMonitoring(page: Page) {
  await mockMonitoring(page);
  await signInAt(page, '/plataforma/planes', asPlatformAdmin);
  await page
    .getByRole('navigation', { name: 'Navegación principal' })
    .getByRole('link', { name: 'Monitoreo' })
    .click();
  await expect(page).toHaveURL('/plataforma/monitoreo');
  await expect(page.getByRole('heading', { level: 1, name: 'Monitoreo' })).toBeVisible();
}

test('shows the DIAN status, the queue and the recent errors of the platform', async ({ page }) => {
  await openMonitoring(page);

  // The time is the generated_at of the answer in Colombia (15:04:05 UTC).
  await expect(
    page.getByText('La información se actualiza sola cada minuto. Última actualización:'),
  ).toContainText('10:04:05');
  await expect(page.getByRole('heading', { name: 'Estado de la DIAN' })).toBeVisible();
  await expect(page.getByText('En línea')).toBeVisible();
  await expect(page.getByText('1 sin respuesta de la DIAN')).toBeVisible();
  await expect(page.getByRole('heading', { name: 'Cola de envíos' })).toBeVisible();
  await expect(page.getByText('La más antigua espera hace 5 min')).toBeVisible();
  await expect(page.getByText('3 enviados, 1 sin confirmar')).toBeVisible();

  const table = page.getByRole('table', { name: 'Errores recientes' });
  await expect(table.getByRole('row')).toHaveCount(3);
  await expect(table.getByRole('row').nth(1)).toContainText('Acme SAS');
  await expect(table.getByRole('row').nth(1)).toContainText('NIT 900123456');
  await expect(table.getByRole('row').nth(1)).toContainText(
    'Documento SETP990001008 rechazado por la DIAN',
  );
  await expect(table.getByRole('row').nth(2)).toContainText('Sistema');
  await expect(table.getByRole('row').nth(2)).toContainText('Correo de aviso');
  await expect(page.getByRole('button', { name: /Recargar|Reintentar|Actualizar/ })).toHaveCount(0);

  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});

test('fits a phone without sideways scrolling and passes axe there', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await mockMonitoring(page);
  await signInAt(page, '/plataforma/monitoreo', asPlatformAdmin);
  await expect(page.getByRole('heading', { level: 1, name: 'Monitoreo' })).toBeVisible();
  await expect(page.getByText('Acme SAS')).toBeVisible();

  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});
