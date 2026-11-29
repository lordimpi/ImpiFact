import { Page, expect, test } from '@playwright/test';
import { seriousViolationsInBothThemes } from './support/axe';
import { pickMenuItem } from './support/menu';
import { pickOption } from './support/select';
import { signInAt } from './support/sign-in';

// Company backups (phase 7b, T7) against the mocked API: the owner's «Respaldos» page under Ajustes and the platform's
// «Generar respaldo» action in the list of companies. The list refreshes by itself while a backup is pending.

const asPlatformAdmin = { companies: [], roles: ['platform_admin'], scopes: ['platform:*'] };

const READY = {
  id: 'b1',
  status: 'ready',
  kind: 'manual',
  requested_by: 'user',
  created_at: '2026-11-28T15:00:00Z',
  completed_at: '2026-11-28T15:02:00Z',
  expires_at: '2026-12-05T15:02:00Z',
  size_bytes: 1_572_864,
};
const SCHEDULED = {
  id: 'b2',
  status: 'ready',
  kind: 'scheduled',
  requested_by: 'system',
  created_at: '2026-11-23T08:00:00Z',
  expires_at: null,
  size_bytes: 2048,
};
const PENDING = {
  id: 'b3',
  status: 'pending',
  kind: 'manual',
  requested_by: 'user',
  created_at: '2026-11-29T13:00:00Z',
};

/** Mocks the company routes; the new backup turns ready on the second read after it was requested. */
async function mockBackups(page: Page) {
  const sent: { schedule: unknown[]; requests: number; downloads: string[] } = {
    schedule: [],
    requests: 0,
    downloads: [],
  };
  let readsAfterRequest = 0;
  let schedule = {
    frequency: 'off',
    next_run_at: null,
    scheduled_to_keep: 4,
    manual_retention_days: 7,
  };
  await page.route(/\/api\/v1\/backups(\?|$)/, (route) => {
    if (route.request().method() === 'POST') {
      sent.requests++;
      return route.fulfill({ status: 202, json: PENDING });
    }
    if (sent.requests === 0) {
      return route.fulfill({ json: { items: [READY, SCHEDULED], has_active: false } });
    }
    readsAfterRequest++;
    const fresh =
      readsAfterRequest >= 2 ? { ...PENDING, status: 'ready', size_bytes: 4096 } : PENDING;
    return route.fulfill({
      json: { items: [fresh, READY, SCHEDULED], has_active: fresh.status !== 'ready' },
    });
  });
  await page.route('**/api/v1/backups/schedule', (route) => {
    if (route.request().method() === 'PUT') {
      const body = route.request().postDataJSON() as { frequency: string };
      sent.schedule.push(body);
      schedule = {
        ...schedule,
        frequency: body.frequency,
        next_run_at: '2026-11-30T05:00:00Z' as never,
      };
    }
    return route.fulfill({ json: schedule });
  });
  await page.route('**/api/v1/backups/*/download', (route) => {
    sent.downloads.push(new URL(route.request().url()).pathname);
    return route.fulfill({
      status: 200,
      body: 'PK',
      headers: {
        'Content-Type': 'application/zip',
        'Content-Disposition': 'attachment; filename="respaldo-900123456-20261128.zip"',
        'Access-Control-Expose-Headers': 'Content-Disposition',
      },
    });
  });
  return sent;
}

const mainNav = (page: Page) => page.getByRole('navigation', { name: 'Navegación principal' });
const table = (page: Page) => page.getByRole('table', { name: 'Respaldos de la empresa' });

test('the owner generates a backup, sees it ready without reloading, downloads it and schedules them', async ({
  page,
}) => {
  // The page asks again every 5 s while the backup is pending: more time than the default 30 s.
  test.setTimeout(90_000);
  const sent = await mockBackups(page);
  await signInAt(page, '/');

  await mainNav(page).getByRole('link', { name: 'Respaldos' }).click();

  await expect(page).toHaveURL('/empresa/respaldos');
  await expect(page.getByRole('heading', { level: 1, name: 'Respaldos' })).toBeVisible();
  await expect(table(page).getByRole('row').nth(1)).toContainText('Listo');
  await expect(table(page).getByRole('row').nth(1)).toContainText('1,5 MB');
  await expect(table(page).getByRole('row').nth(2)).toContainText('Se conserva');
  await expect(page.getByText('Nunca incluye secretos', { exact: false })).toBeVisible();
  await expect(page.getByRole('button', { name: /Recargar/ })).toHaveCount(0);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });

  // Generate one: it shows pending and turns ready by itself (the page asks again every 5 s).
  await page.getByRole('button', { name: 'Generar respaldo' }).click();
  await expect(table(page).getByRole('row').nth(1)).toContainText('Pendiente');
  await expect(page.getByRole('button', { name: 'Generar respaldo' })).toBeDisabled();
  await expect(table(page).getByRole('row').nth(1)).toContainText('Listo', { timeout: 20_000 });
  await expect(
    page.getByRole('status').filter({ hasText: 'El respaldo está listo para descargar.' }),
  ).toHaveCount(1);
  await expect(page.getByRole('button', { name: 'Generar respaldo' })).toBeEnabled();
  expect(sent.requests).toBe(1);

  // Download it with the session token.
  const download = page.waitForEvent('download');
  await table(page)
    .getByRole('row')
    .nth(2)
    .getByRole('button', { name: /^Descargar el respaldo/ })
    .click();
  expect((await download).suggestedFilename()).toBe('respaldo-900123456-20261128.zip');
  expect(sent.downloads).toEqual(['/api/v1/backups/b1/download']);

  // Schedule them every month.
  await pickOption(page, page.getByRole('combobox', { name: 'Frecuencia' }), 'Mensual');
  await expect(page.getByText('Los respaldos se generarán cada mes.')).toBeVisible();
  await expect(
    page.getByText(/Próximo respaldo programado: 30 de noviembre de 2026/),
  ).toBeVisible();
  expect(sent.schedule).toEqual([{ frequency: 'monthly' }]);
});

test('the backups page fits a phone without sideways scrolling and passes axe there', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await mockBackups(page);
  await signInAt(page, '/empresa/respaldos');
  await expect(table(page).getByRole('row').nth(1)).toContainText('Listo');

  const overflow = await page.evaluate(
    () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
  );
  expect(overflow).toBeLessThanOrEqual(0);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});

test('the platform generates the backup of a company from its row menu and downloads it', async ({
  page,
}) => {
  test.setTimeout(90_000);
  const requests: string[] = [];
  let ready = false;
  await signInAt(page, '/plataforma/empresas', asPlatformAdmin);
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: [] } }),
  );
  await page.route(/\/api\/v1\/platform\/companies(\?|$)/, (route) =>
    route.fulfill({
      json: {
        items: [
          {
            id: 'c-1',
            name: 'Acme SAS',
            nit: '900123456',
            dv: '7',
            email: 'a@acme.test',
            is_active: true,
          },
        ],
        next_cursor: null,
      },
    }),
  );
  await page.route(/\/api\/v1\/platform\/companies\/900123456\/backups(\?|$)/, (route) => {
    if (route.request().method() === 'POST') {
      requests.push('POST');
      return route.fulfill({ status: 202, json: PENDING });
    }
    const items =
      requests.length === 0
        ? []
        : [{ ...PENDING, status: ready ? 'ready' : 'pending', size_bytes: 2048 }];
    ready = requests.length > 0;
    return route.fulfill({
      json: { items, has_active: items.some((item) => item.status === 'pending') },
    });
  });
  await page.route('**/api/v1/platform/companies/900123456/backups/*/download', (route) =>
    route.fulfill({
      status: 200,
      body: 'PK',
      headers: {
        'Content-Type': 'application/zip',
        'Content-Disposition': 'attachment; filename="respaldo-900123456-20261129.zip"',
        'Access-Control-Expose-Headers': 'Content-Disposition',
      },
    }),
  );
  await page.reload();
  await expect(page.getByRole('table', { name: 'Empresas de la plataforma' })).toContainText(
    'Acme SAS',
  );

  await pickMenuItem(page, 'Acciones de Acme SAS', 'Generar respaldo');

  const dialog = page.getByRole('dialog', { name: 'Respaldos de Acme SAS' });
  await expect(dialog).toContainText('Pendiente');
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
  await expect(dialog).toContainText('Listo', { timeout: 20_000 });
  expect(requests).toEqual(['POST']);

  const download = page.waitForEvent('download');
  await dialog.getByRole('button', { name: /^Descargar el respaldo/ }).click();
  expect((await download).suggestedFilename()).toBe('respaldo-900123456-20261129.zip');
});
