import { expect, test } from '@playwright/test';
import { seriousViolations, seriousViolationsInBothThemes } from './support/axe';
import { openMenu, pickMenuItem } from './support/menu';
import { pressLikeAPerson } from './support/press';
import { signInAt } from './support/sign-in';

// Plataforma (feature-platform) contra la Api simulada: un administrador sin empresa activa trae `platform:*`.

const PLANS = [
  { id: 1, name: 'Pyme 300', period: 1, qty_docs_invoice: 300, state: true },
  { id: 2, name: 'Anual 5000', period: 2, qty_docs_invoice: 5000, state: true },
];

const asPlatformAdmin = { companies: [], roles: ['platform_admin'], scopes: ['platform:*'] };

const COMPANIES = [
  {
    id: 'c-1',
    name: 'Acme SAS',
    nit: '900123456',
    dv: '7',
    email: 'facturas@acme.test',
    is_active: true,
    plan_id: 1,
    plan_name: 'Pyme 300',
  },
  {
    id: 'c-2',
    name: 'Beta Ltda',
    nit: '800111222',
    dv: '3',
    email: 'beta@beta.test',
    is_active: true,
    plan_id: null,
    plan_name: null,
  },
];

test('assigns a plan to a company picked from the searchable list', async ({ page }) => {
  await signInAt(page, '/plataforma/empresas', asPlatformAdmin);
  const assigned: { url: string; body: unknown }[] = [];
  const searches: (string | null)[] = [];
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: PLANS } }),
  );
  await page.route(/\/api\/v1\/platform\/companies(\?|$)/, (route) => {
    const search = new URL(route.request().url()).searchParams.get('search');
    searches.push(search);
    const items = COMPANIES.filter(
      (company) => !search || company.name.toLowerCase().includes(search.toLowerCase()),
    );
    return route.fulfill({ json: { items, next_cursor: null } });
  });
  await page.route('**/api/v1/companies/*/plan', (route) => {
    assigned.push({ url: route.request().url(), body: route.request().postDataJSON() });
    return route.fulfill({
      json: {
        success: true,
        plan: PLANS[1],
        start_plan_date: '2026-11-17T20:00:00Z',
      },
    });
  });
  await page.reload();

  await expect(
    page.getByRole('heading', { level: 1, name: 'Empresas de la plataforma' }),
  ).toBeVisible();
  const table = page.getByRole('table', { name: 'Empresas de la plataforma' });
  await expect(table.getByText('Pyme 300')).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);

  await page.getByRole('searchbox', { name: 'Buscar empresa' }).fill('beta');
  await expect(table.getByText('Acme SAS')).toHaveCount(0);
  expect(searches.at(-1)).toBe('beta');

  // One «Acciones» menu per row; axe checks it open too.
  const menu = await openMenu(page, 'Acciones de Beta Ltda');
  await expect(menu.getByRole('menuitem')).toHaveText([
    'Asignar plan',
    'Crear usuario',
    'Usuarios',
    'Generar respaldo',
    'Respaldos',
    'Desactivar',
  ]);
  expect(await seriousViolations(page)).toEqual([]);
  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();

  await pickMenuItem(page, 'Acciones de Beta Ltda', 'Asignar plan');
  const dialog = page.getByRole('dialog', { name: 'Asignar plan a Beta Ltda' });
  const plan = dialog.getByRole('combobox', { name: 'Plan' });
  await expect(plan).toHaveText('Elija un plan');
  expect(await seriousViolations(page)).toEqual([]);
  // The ui-select list opens over the page, outside the dialog; axe checks it open too.
  await plan.click();
  const option = page.getByRole('option', { name: 'Anual 5000', exact: true });
  await expect(option).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);
  await option.click();
  await expect(plan).toHaveText('Anual 5000');
  await dialog.getByRole('button', { name: 'Asignar plan' }).click();

  await expect(
    page.getByText(/Se asignó el plan Anual 5000 a Beta Ltda \(NIT 800111222\)/),
  ).toBeVisible();
  await expect(table.getByText('Anual 5000')).toBeVisible();
  expect(assigned).toHaveLength(1);
  expect(assigned[0]!.url).toContain('/api/v1/companies/800111222/plan');
  expect(assigned[0]!.body).toEqual({ plan_id: 2 });
});

test('deactivates and reactivates a company after the confirmation, and the row follows by itself', async ({
  page,
}) => {
  await signInAt(page, '/plataforma/empresas', asPlatformAdmin);
  const calls: string[] = [];
  let listed = 0;
  let active = true;
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: PLANS } }),
  );
  await page.route(/\/api\/v1\/platform\/companies(\?|$)/, (route) => {
    listed += 1;
    return route.fulfill({ json: { items: COMPANIES, next_cursor: null } });
  });
  await page.route(/\/api\/v1\/platform\/companies\/\d+\/(deactivate|reactivate)$/, (route) => {
    const url = new URL(route.request().url()).pathname;
    calls.push(`${route.request().method()} ${url}`);
    active = url.endsWith('/reactivate');
    return route.fulfill({
      json: {
        ...COMPANIES[0],
        is_active: active,
        changed: true,
        revoked_api_keys: active ? 0 : 2,
        signed_out_users: active ? 0 : 1,
      },
    });
  });
  await page.reload();

  const table = page.getByRole('table', { name: 'Empresas de la plataforma' });
  const acme = table.getByRole('row').filter({ hasText: 'Acme SAS' });
  await expect(acme.getByText('Activa', { exact: true })).toBeVisible();

  await pickMenuItem(page, 'Acciones de Acme SAS', 'Desactivar');
  const confirm = page.getByRole('alertdialog', { name: '¿Desactivar Acme SAS?' });
  await expect(confirm).toBeVisible();
  await expect(confirm).toContainText('Sus API keys se revocan para siempre');
  await expect(confirm).toContainText('Las facturas y demás documentos se conservan');
  // The safe choice has the focus, and Escape only closes the question.
  await expect(confirm.getByRole('button', { name: 'Cancelar' })).toBeFocused();
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
  await page.keyboard.press('Escape');
  await expect(confirm).toBeHidden();
  expect(calls).toEqual([]);

  await pickMenuItem(page, 'Acciones de Acme SAS', 'Desactivar');
  await confirm.getByRole('button', { name: 'Desactivar empresa' }).click();
  await expect(
    page.getByText(
      'Se desactivó Acme SAS (NIT 900123456). API keys revocadas: 2. Usuarios con la sesión cerrada: 1.',
    ),
  ).toBeVisible();
  await expect(acme.getByText('Inactiva', { exact: true })).toBeVisible();

  const menu = await openMenu(page, 'Acciones de Acme SAS');
  await expect(menu.getByRole('menuitem', { name: 'Reactivar', exact: true })).toBeVisible();
  await expect(menu.getByRole('menuitem', { name: 'Desactivar', exact: true })).toHaveCount(0);
  await page.keyboard.press('Escape');
  await expect(menu).toBeHidden();

  await pickMenuItem(page, 'Acciones de Acme SAS', 'Reactivar');
  await page
    .getByRole('alertdialog', { name: '¿Reactivar Acme SAS?' })
    .getByRole('button', { name: 'Reactivar empresa' })
    .click();
  await expect(page.getByText(/Se reactivó Acme SAS \(NIT 900123456\)/)).toBeVisible();
  await expect(acme.getByText('Activa', { exact: true })).toBeVisible();
  expect(calls).toEqual([
    'POST /api/v1/platform/companies/900123456/deactivate',
    'POST /api/v1/platform/companies/900123456/reactivate',
  ]);
  expect(listed).toBe(1);
});

test('fits every company on one line at 1366×768, with its NIT and its actions menu', async ({
  page,
}) => {
  await page.setViewportSize({ width: 1366, height: 768 });
  await signInAt(page, '/plataforma/empresas', asPlatformAdmin);
  const companies = [
    ['Café La Montaña SAS', '901458321', '4', 'facturacion@cafelamontana.example', 'Pyme 300'],
    ['Distribuidora El Roble Ltda', '900874512', '4', 'contabilidad@elroble.example', 'Anual 5000'],
    ['Ferretería El Tornillo SAS', '901236547', '9', 'ventas@eltornillo.example', null],
  ].map(([name, nit, dv, email, plan], index) => ({
    id: `c-${index}`,
    name,
    nit,
    dv,
    email,
    is_active: true,
    plan_id: plan ? 1 : null,
    plan_name: plan,
    // The worst case of a real list: the three certificate alerts exclude each other, so a company has at most three
    // alerts at once; and one company without any.
    alerts: [
      ['certificate_expired', 'incomplete_setup', 'resolution_alert'],
      ['no_certificate', 'incomplete_setup'],
      [],
    ][index],
  }));
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: PLANS } }),
  );
  await page.route(/\/api\/v1\/platform\/companies(\?|$)/, (route) =>
    route.fulfill({ json: { items: companies, next_cursor: null } }),
  );
  await page.reload();

  const table = page.getByRole('table', { name: 'Empresas de la plataforma' });
  await expect(table.getByRole('button', { name: /^Acciones de/ })).toHaveCount(3);
  // A cell is on one line when every box of its text starts at about the same height (a second line is ~20 px lower).
  const oneLine = await table.evaluate((element) =>
    Array.from(element.querySelectorAll('tbody tr'), (row) =>
      Array.from(row.querySelectorAll('td'), (cell) => {
        const tops: number[] = [];
        const walker = document.createTreeWalker(cell, NodeFilter.SHOW_TEXT);
        for (let node = walker.nextNode(); node; node = walker.nextNode()) {
          if (node.textContent?.trim()) {
            const range = document.createRange();
            range.selectNodeContents(node);
            tops.push(...Array.from(range.getClientRects(), (rect) => rect.top));
          }
        }
        return Math.max(...tops) - Math.min(...tops) < 10;
      }),
    ),
  );
  expect(oneLine).toEqual([
    [true, true, true, true, true, true, true],
    [true, true, true, true, true, true, true],
    [true, true, true, true, true, true, true],
  ]);
  await expect(
    table.getByRole('list', { name: 'Alertas de Café La Montaña SAS' }).getByRole('listitem'),
  ).toHaveCount(3);
  await expect(table.getByRole('cell', { name: '901458321-4', exact: true })).toHaveCSS(
    'white-space',
    'nowrap',
  );
});

test('filters the companies by alert from a shared link and the cards, and exports the filtered list', async ({
  page,
}) => {
  // Two axe runs in both themes.
  test.slow();
  const flagged = [
    { ...COMPANIES[0]!, alerts: ['certificate_expired', 'incomplete_setup'] },
    { ...COMPANIES[1]!, alerts: ['no_certificate', 'incomplete_setup'] },
  ];
  const listed: URLSearchParams[] = [];
  const exported: { url: URL; authorization: string | undefined }[] = [];
  await signInAt(page, '/plataforma/empresas?alerta=certificate_expired', asPlatformAdmin);
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: PLANS } }),
  );
  await page.route(/\/api\/v1\/platform\/companies(\?|$)/, (route) => {
    const params = new URL(route.request().url()).searchParams;
    listed.push(params);
    const alert = params.get('alert');
    const items = flagged.filter((company) => !alert || company.alerts.includes(alert));
    return route.fulfill({ json: { items, next_cursor: null } });
  });
  await page.route(/\/api\/v1\/platform\/companies\/alerts(\?|$)/, (route) =>
    route.fulfill({
      json: {
        total: 2,
        certificate_expired: 1,
        certificate_expiring: 0,
        no_certificate: 1,
        incomplete_setup: 2,
        resolution_alert: 0,
      },
    }),
  );
  await page.route(/\/api\/v1\/platform\/companies\/export\.(csv|xlsx)(\?|$)/, (route) => {
    exported.push({
      url: new URL(route.request().url()),
      authorization: route.request().headers()['authorization'],
    });
    return route.fulfill({
      body: 'Razón social;NIT\r\nBeta Ltda;800111222-3\r\n',
      headers: {
        'Content-Type': 'text/csv; charset=utf-8',
        'Content-Disposition': 'attachment; filename="empresas.csv"',
        'Access-Control-Expose-Headers': 'Content-Disposition',
      },
    });
  });
  await page.reload();

  // The shared link opens the list with its filter applied.
  const table = page.getByRole('table', { name: 'Empresas de la plataforma' });
  await expect(table.getByText('Acme SAS')).toBeVisible();
  await expect(table.getByText('Beta Ltda')).toHaveCount(0);
  expect(listed.at(-1)!.get('alert')).toBe('certificate_expired');
  const cards = page.getByRole('group', { name: 'Filtrar por alerta' });
  await expect(cards.getByRole('button')).toHaveText([
    /Todas\s*2/,
    /Certificado vencido\s*1/,
    /Certificado por vencer\s*0/,
    /Sin certificado\s*1/,
    /Configuración incompleta\s*2/,
    /Resolución por agotar o vencer\s*0/,
  ]);
  const expired = cards.getByRole('button', { name: 'Certificado vencido: 1 empresa' });
  await expect(expired).toHaveAttribute('aria-pressed', 'true');
  await expect(cards.getByRole('button', { name: 'Todas: 2 empresas' })).toHaveAttribute(
    'aria-pressed',
    'false',
  );
  await expect(
    table.getByRole('list', { name: 'Alertas de Acme SAS' }).getByRole('listitem'),
  ).toHaveText(['Certificado vencido', 'Configuración incompleta']);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });

  // Another card switches the filter, through the URL.
  await cards.getByRole('button', { name: 'Sin certificado: 1 empresa' }).click();
  await expect(page).toHaveURL('/plataforma/empresas?alerta=no_certificate');
  await expect(table.getByText('Beta Ltda')).toBeVisible();
  await expect(table.getByText('Acme SAS')).toHaveCount(0);
  await expect(expired).toHaveAttribute('aria-pressed', 'false');
  expect(listed.at(-1)!.get('alert')).toBe('no_certificate');

  // The export carries the current filter and goes with the token, not through a plain link.
  const download = page.waitForEvent('download');
  await pickMenuItem(page, 'Exportar', 'CSV');
  expect((await download).suggestedFilename()).toBe('empresas.csv');
  expect(exported).toHaveLength(1);
  expect(exported[0]!.url.pathname).toBe('/api/v1/platform/companies/export.csv');
  expect(exported[0]!.url.searchParams.get('alert')).toBe('no_certificate');
  expect(exported[0]!.url.searchParams.has('search')).toBe(false);
  expect(exported[0]!.authorization).toMatch(/^Bearer /);
  await expect(page.getByText('Se descargó el archivo CSV de las empresas.')).toBeVisible();

  // On a phone the cards and the stacked rows fit the width: the page never scrolls sideways.
  await page.setViewportSize({ width: 375, height: 812 });
  await expect(cards.getByRole('button')).toHaveCount(6);
  expect(
    await page.evaluate(
      () => document.documentElement.scrollWidth <= document.documentElement.clientWidth,
    ),
  ).toBe(true);
  expect(await seriousViolations(page)).toEqual([]);
});

test('cancels a new plan without showing required errors', async ({ page }) => {
  await signInAt(page, '/plataforma/planes', asPlatformAdmin);
  await page.route('**/api/v1/plans', (route) =>
    route.fulfill({ json: { success: true, data: PLANS } }),
  );
  await page.reload();

  await page.getByRole('button', { name: 'Nuevo plan' }).click();
  const dialog = page.getByRole('dialog', { name: 'Nuevo plan' });
  await expect(dialog.getByLabel('Nombre')).toBeFocused();

  // Leaving the focused empty field to press Cancelar must not validate it: the dialog just closes.
  await pressLikeAPerson(page, dialog.getByRole('button', { name: 'Cancelar' }));

  await expect(dialog).toBeHidden();
  await expect(page.getByText('Este campo es obligatorio.')).toHaveCount(0);
});

test('lists the plans with the platform menu', async ({ page }) => {
  const createdPlans: unknown[] = [];
  await signInAt(page, '/plataforma/planes', asPlatformAdmin);
  await page.route('**/api/v1/plans', (route) => {
    if (route.request().method() === 'POST') {
      createdPlans.push(route.request().postDataJSON());
      return route.fulfill({
        status: 201,
        json: { success: true, plan: { id: 3, name: 'Micro 50' } },
      });
    }
    return route.fulfill({ json: { success: true, data: PLANS } });
  });
  await page.reload();

  const nav = page.getByRole('navigation', { name: 'Navegación principal' });
  await expect(nav.getByRole('link', { name: 'Planes', exact: true })).toBeVisible();
  await expect(page.getByRole('table', { name: 'Planes' }).getByText('Anual 5000')).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);

  await page.getByRole('button', { name: 'Nuevo plan' }).click();
  const dialog = page.getByRole('dialog', { name: 'Nuevo plan' });
  // On open the focus goes to the first field, not to its help button: no tooltip opens by itself.
  await expect(dialog.getByLabel('Nombre')).toBeFocused();
  await expect(dialog.locator('.ui-help__tooltip--open')).toHaveCount(0);
  // El id lo asigna el Api: no se pide al crear. Cada campo trae un ejemplo y su explicación.
  await expect(dialog.getByLabel(/Id del plan/)).toHaveCount(0);
  await expect(dialog.getByLabel('Nombre')).toHaveAttribute(
    'placeholder',
    'Por ejemplo, Mensual 100',
  );
  await dialog.getByRole('button', { name: 'Ayuda sobre Documentos por periodo' }).hover();
  await expect(
    dialog.getByRole('tooltip').filter({ hasText: 'en cada periodo del plan' }),
  ).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);

  await dialog.getByLabel('Nombre').fill('Micro 50');
  await dialog.getByLabel('Facturas y notas', { exact: true }).pressSequentially('50a');
  await expect(dialog.getByLabel('Facturas y notas', { exact: true })).toHaveValue('50');
  await dialog.getByRole('button', { name: 'Guardar' }).click();
  await expect(dialog).toBeHidden();
  expect(createdPlans).toHaveLength(1);
  expect(createdPlans[0]).not.toHaveProperty('id');
  expect(createdPlans[0]).toMatchObject({ name: 'Micro 50', qty_docs_invoice: 50 });
});

test('sells the health-sector invoice as its own package with its quota', async ({ page }) => {
  const savedPlans: unknown[] = [];
  await signInAt(page, '/plataforma/planes', asPlatformAdmin);
  await page.route('**/api/v1/plans', (route) => {
    if (route.request().method() === 'POST') {
      savedPlans.push(route.request().postDataJSON());
      return route.fulfill({
        status: 201,
        json: { success: true, plan: { id: 3, name: 'IPS 500' } },
      });
    }
    return route.fulfill({
      json: {
        success: true,
        data: [
          ...PLANS,
          {
            id: 4,
            name: 'Salud 200',
            period: 3,
            qty_docs_invoice: 100,
            qty_docs_health: 200,
            families: ['invoice', 'health_invoice'],
            state: true,
          },
        ],
      },
    });
  });
  await page.reload();

  const table = page.getByRole('table', { name: 'Planes' });
  await expect(table.getByRole('columnheader', { name: 'Sector salud' })).toBeVisible();
  await expect(table.getByRole('row', { name: /Salud 200/ }).getByText('No incluido')).toHaveCount(
    3,
  );

  await page.getByRole('button', { name: 'Nuevo plan' }).click();
  const dialog = page.getByRole('dialog', { name: 'Nuevo plan' });
  const health = dialog.getByLabel('Factura del sector salud', { exact: true });
  await expect(health).toHaveCount(0);
  await dialog.getByLabel('Incluye factura del sector salud').check();
  await expect(health).toBeVisible();
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });

  await dialog.getByLabel('Nombre').fill('IPS 500');
  await dialog.getByLabel('Incluye documento soporte').uncheck();
  await dialog.getByLabel('Facturas y notas', { exact: true }).fill('50');
  await dialog.getByLabel('Nómina electrónica', { exact: true }).fill('0');
  await dialog.getByLabel('Eventos RADIAN', { exact: true }).fill('0');
  await health.fill('500');
  await dialog.getByRole('button', { name: 'Guardar' }).click();

  await expect(dialog).toBeHidden();
  expect(savedPlans[0]).toMatchObject({
    name: 'IPS 500',
    families: ['invoice', 'payroll', 'events', 'health_invoice'],
    qty_docs_ds: 0,
    qty_docs_health: 500,
  });
});
