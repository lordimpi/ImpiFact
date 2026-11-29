import { Page, expect, test } from '@playwright/test';
import { seriousViolationsInBothThemes } from './support/axe';
import { signInAt } from './support/sign-in';

// Visor de auditoría de la plataforma (`/plataforma/logs`) contra la Api simulada: solo el administrador sin empresa.

const asPlatformAdmin = { companies: [], roles: ['platform_admin'], scopes: ['platform:*'] };

const NEWEST = {
  id: 42,
  created_at: '2026-01-14T20:30:00Z',
  company_id: 'c-1',
  company_name: 'Acme SAS',
  company_nit: '900123456',
  company_dv: '7',
  actor_type: 'user',
  actor_id: '3f2a6c1e-8a51-4f3e-9d0b-6c8f1a2b3c4d',
  action: 'company.updated',
  entity_type: 'Company',
  entity_id: 'c-1',
  correlation_id: '0HN8Q2J4K6L8M0N2P4R6T8V0X2Z4',
  ip: '203.0.113.7',
  user_agent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko)',
  changes: {
    business_name: { old: 'Acme', new: 'Acme SAS' },
    PinCipher: '***',
    address: { old: 'Calle 1 # 2-3, Bogotá', new: 'Carrera 45 # 67-89, oficina 1201, Medellín' },
  },
};

const OLDER = {
  ...NEWEST,
  id: 17,
  created_at: '2026-01-10T13:00:00Z',
  action: 'software.saved',
  entity_type: 'CompanySoftware',
  entity_id: 'sw-1',
  changes: null,
};

interface AuditRequest {
  cursor: string | null;
  actorType: string | null;
  limit: string | null;
}

async function mockAuditLogs(page: Page): Promise<AuditRequest[]> {
  const requests: AuditRequest[] = [];
  await page.route(/\/api\/v1\/platform\/audit-logs(\?|$)/, (route) => {
    const params = new URL(route.request().url()).searchParams;
    const cursor = params.get('cursor');
    requests.push({ cursor, actorType: params.get('actor_type'), limit: params.get('limit') });
    return route.fulfill({
      json: cursor
        ? { items: [OLDER], next_cursor: null }
        : { items: [NEWEST], next_cursor: 'page-2' },
    });
  });
  return requests;
}

const noSidewaysScroll = (page: Page, caption: string) =>
  Promise.all([
    page.locator('html').evaluate((element) => element.scrollWidth > element.clientWidth),
    page
      .getByRole('region', { name: caption })
      .evaluate((element) => element.scrollWidth > element.clientWidth),
  ]);

test('opens the audit viewer with a filter in the URL, pages and shows the detail of a log', async ({
  page,
}) => {
  const requests = await mockAuditLogs(page);
  await signInAt(page, '/plataforma/logs?actor=user', asPlatformAdmin);

  await expect(
    page.getByRole('heading', { level: 1, name: 'Registros de auditoría' }),
  ).toBeVisible();
  const nav = page.getByRole('navigation', { name: 'Navegación principal' });
  await expect(nav.getByRole('link', { name: 'Auditoría' })).toHaveAttribute(
    'aria-current',
    'page',
  );
  const table = page.getByRole('table', { name: 'Registros de auditoría' });
  // A known action shows its Spanish label with its name below; an unknown one, only its name.
  await expect(table.getByText('Datos de la empresa actualizados')).toBeVisible();
  await expect(table.getByText('company.updated')).toBeVisible();
  await expect(page.getByRole('combobox', { name: 'Actor' })).toHaveText('Usuario del panel');
  expect(requests.at(-1)).toEqual({ cursor: null, actorType: 'user', limit: '20' });
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });

  await page.getByRole('button', { name: 'Siguiente' }).click();
  await expect(table.getByText('software.saved')).toBeVisible();
  expect(requests.at(-1)).toEqual({ cursor: 'page-2', actorType: 'user', limit: '20' });
  await expect(page).toHaveURL('/plataforma/logs?actor=user');

  await page.getByRole('button', { name: 'Anterior' }).click();
  await expect(table.getByText('company.updated')).toBeVisible();
  expect(requests.at(-1)?.cursor).toBeNull();

  await page
    .getByRole('button', { name: /Ver el detalle de Datos de la empresa actualizados/ })
    .click();
  const dialog = page.getByRole('dialog', { name: 'Registro 42' });
  await expect(dialog).toBeVisible();
  const changes = dialog.getByRole('region', { name: 'Cambios guardados' });
  await expect(changes).toContainText('"PinCipher": "***"');
  await expect(changes).toContainText('"new": "Acme SAS"');
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });

  await dialog.getByRole('button', { name: 'Cerrar' }).first().click();
  await expect(dialog).toBeHidden();
});

test('fits a phone without scrolling sideways, list and detail', async ({ page }) => {
  await page.setViewportSize({ width: 360, height: 780 });
  await mockAuditLogs(page);
  await signInAt(page, '/plataforma/logs', asPlatformAdmin);

  const table = page.getByRole('table', { name: 'Registros de auditoría' });
  await expect(table.getByText('company.updated')).toBeVisible();
  expect(await noSidewaysScroll(page, 'Registros de auditoría')).toEqual([false, false]);

  await page
    .getByRole('button', { name: /Ver el detalle de Datos de la empresa actualizados/ })
    .click();
  const changes = page.getByRole('dialog').getByRole('region', { name: 'Cambios guardados' });
  await expect(changes).toBeVisible();
  expect(await changes.evaluate((element) => element.scrollWidth > element.clientWidth)).toBe(
    false,
  );
  expect(
    await page.locator('html').evaluate((element) => element.scrollWidth > element.clientWidth),
  ).toBe(false);
});
