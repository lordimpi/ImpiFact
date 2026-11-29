import { Page, expect, test } from '@playwright/test';
import { seriousViolationsInBothThemes } from './support/axe';
import { openMenu } from './support/menu';
import { signInAt } from './support/sign-in';

// Staff roles of phase 7b (S5.1) against the mocked API: the menu of each role shows only what it may do, a direct
// URL to a forbidden page is guarded, the users page offers the new roles with their Spanish descriptions and the API
// key form offers `invoices:write`. The guards only hide screens; the API decides.

const ACCOUNTANT = { roles: ['accountant'], scopes: ['documents:read'] };
const ASSISTANT = { roles: ['billing_assistant'], scopes: ['documents:read', 'invoices:write'] };
const ADMIN = { roles: ['admin'], scopes: ['documents:read', 'documents:write', 'config:write'] };
const NIT = '900123456';

const mainNav = (page: Page) => page.getByRole('navigation', { name: 'Navegación principal' });
const section = (page: Page, name: string) => mainNav(page).getByRole('list', { name });

/** Users of the company in the mock: the signed-in administrator (`user-1`), an owner and a seller. */
async function mockUsers(page: Page) {
  const items = [
    {
      id: 'user-1',
      email: 'ana@example.test',
      name: 'Ana Gómez',
      phone: null,
      role: 'admin',
      is_active: true,
    },
    {
      id: 'user-2',
      email: 'olga@example.test',
      name: 'Olga Dueña',
      phone: null,
      role: 'owner',
      is_active: true,
    },
    {
      id: 'user-3',
      email: 'carlos@example.test',
      name: 'Carlos Ruiz',
      phone: null,
      role: 'seller',
      is_active: true,
    },
  ];
  await page.route(`**/api/v1/companies/${NIT}/users`, (route) =>
    route.fulfill({ json: { items } }),
  );
}

test('the accountant sees only the documents, the plan and the notifications', async ({ page }) => {
  await signInAt(page, '/', ACCOUNTANT);

  await expect(section(page, 'Emisión')).toHaveCount(0);
  await expect(section(page, 'Consulta').getByRole('link')).toHaveText([
    'Documentos',
    'Documentos recibidos',
  ]);
  await expect(section(page, 'Ajustes').getByRole('link')).toHaveText(['Mi plan', 'Avisos']);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});

test('the billing assistant issues invoices and notes but sees no support document nor settings', async ({
  page,
}) => {
  await signInAt(page, '/', ASSISTANT);

  await expect(section(page, 'Emisión').getByRole('link')).toHaveText([
    'Nueva factura',
    'Nota crédito',
    'Nota débito',
  ]);
  await expect(section(page, 'Consulta').getByRole('link')).toHaveText([
    'Documentos',
    'Documentos recibidos',
    'Clientes',
    'Productos',
  ]);
  await expect(section(page, 'Ajustes').getByRole('link')).toHaveText(['Avisos']);
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});

test('the administrator sees the same menu as the owner', async ({ page }) => {
  await signInAt(page, '/', ADMIN);

  await expect(section(page, 'Emisión').getByRole('link')).toHaveText([
    'Nueva factura',
    'Nota crédito',
    'Nota débito',
    'Documento soporte',
  ]);
  await expect(section(page, 'Ajustes').getByRole('link')).toHaveText([
    'Empresa',
    'Paso a producción',
    'Usuarios',
    'Respaldos',
    'Llaves de API',
    'Mi plan',
    'Avisos',
  ]);
});

for (const [who, session, path] of [
  ['billing assistant', ASSISTANT, '/documentos/documento-soporte'],
  ['billing assistant', ASSISTANT, '/empresa/usuarios'],
  ['accountant', ACCOUNTANT, '/documentos/nuevo'],
  ['accountant', ACCOUNTANT, '/llaves-api'],
] as const) {
  test(`a direct URL to ${path} sends the ${who} to the home page`, async ({ page }) => {
    await signInAt(page, '/', session);

    await page.goto(path);

    await expect(page).toHaveURL('/');
  });
}

test('the users page explains the roles and the administrator does not manage owners', async ({
  page,
}) => {
  await mockUsers(page);
  await signInAt(page, '/empresa/usuarios', ADMIN);

  const guide = page.locator('ui-card').filter({ hasText: 'Qué puede hacer cada rol' });
  await expect(guide).toContainText('Auxiliar de facturación');
  await expect(guide).toContainText('No emite documento soporte, no registra eventos RADIAN');
  await expect(guide).toContainText('Contador');
  await expect(guide).toContainText('Consulta documentos, reportes y exportaciones');
  const owner = page.getByRole('row').filter({ has: page.getByText('olga@example.test') });
  await expect(owner).toContainText(
    'Solo un dueño puede cambiar el rol de un dueño o desactivarlo.',
  );
  await expect(owner.getByRole('button')).toHaveCount(0);

  const menu = await openMenu(page, 'Cambiar rol: Carlos Ruiz');
  await expect(menu.getByRole('menuitem')).toHaveText([
    'Administrador',
    'Auxiliar de facturación',
    'Contador',
  ]);
  await page.keyboard.press('Escape');

  await page.getByRole('button', { name: 'Nuevo usuario' }).click();
  const dialog = page.getByRole('dialog', { name: 'Nuevo usuario' });
  await expect(dialog).toContainText('Emite y consulta todos los documentos');
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});

test('the API key form offers invoices:write to the owner', async ({ page }) => {
  await signInAt(page, '/llaves-api');

  await expect(
    page.getByRole('checkbox', { name: /Emitir solo facturas y sus notas crédito y débito/ }),
  ).toBeVisible();
  expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
});
