import { Page, expect, test } from '@playwright/test';
import { readFileSync } from 'node:fs';
import path from 'node:path';
import { seriousViolationsInBothThemes } from './support/axe';
import { signInAt } from './support/sign-in';

/*
 * Manual web público (/manual/, generado con `npm run manual:web` desde docs/manual): se abre sin iniciar sesión, se
 * recorre por el contenido y por anterior y siguiente, se busca y se abre desde la barra superior del panel.
 */

const START = '/manual/index.html';
const contents = (page: Page) => page.getByRole('navigation', { name: 'Contenido' });
const title = (page: Page) => page.getByRole('heading', { level: 1 });
const searchField = (page: Page) => page.getByRole('searchbox', { name: 'Buscar en el manual' });

interface CspWindow {
  cspViolations: string[];
}

test('opens the web manual without signing in and moves through its pages', async ({ page }) => {
  const apiCalls: string[] = [];
  page.on('request', (request) => {
    if (new URL(request.url()).pathname.startsWith('/api/')) {
      apiCalls.push(request.url());
    }
  });

  await page.goto(START);
  await expect(page).toHaveTitle('Manual de uso de ImpiFact');
  await expect(title(page)).toHaveText('Manual de uso de ImpiFact');

  await contents(page).getByRole('link', { name: 'Ingresar al panel' }).click();
  await expect(page).toHaveURL(/\/manual\/ingresar-al-panel\.html$/);
  await expect(page).toHaveTitle('Ingresar al panel · Manual de uso de ImpiFact');
  await expect(title(page)).toHaveText('Ingresar al panel');
  await expect(contents(page).getByRole('link', { name: 'Ingresar al panel' })).toHaveAttribute(
    'aria-current',
    'page',
  );

  // Each «###» of the page has an anchor in the contents.
  await contents(page).getByRole('link', { name: 'Recuperar la contraseña' }).click();
  await expect(page).toHaveURL(/#recuperar-la-contrasena$/);
  await expect(
    page.getByRole('heading', { level: 2, name: 'Recuperar la contraseña' }),
  ).toBeInViewport();

  const image = page.getByRole('img', { name: 'Pantalla «Recuperar la contraseña».' });
  await image.scrollIntoViewIfNeeded();
  await expect
    .poll(() => image.evaluate((element: HTMLImageElement) => element.naturalWidth))
    .toBeGreaterThan(0);

  await page.getByRole('link', { name: /^Siguiente/ }).click();
  await expect(page).toHaveURL(/\/manual\/la-pantalla-del-panel\.html$/);
  await expect(title(page)).toHaveText('La pantalla del panel');

  await page.getByRole('link', { name: /^Anterior/ }).click();
  await expect(title(page)).toHaveText('Ingresar al panel');

  expect(apiCalls).toEqual([]);
});

test('searches the manual and opens a result', async ({ page }) => {
  await page.goto(START);

  await searchField(page).fill('certificado');
  await searchField(page).press('Enter');

  await expect(page).toHaveURL(/\/manual\/buscar\.html\?q=certificado$/);
  const status = page.getByRole('status');
  await expect(status).toHaveText(/^\d+ resultados para «certificado»\.$/);
  await expect(searchField(page)).toHaveValue('certificado');

  // The results follow what is typed on the search page.
  await searchField(page).fill('xyzzy');
  await expect(status).toHaveText('No hay resultados para «xyzzy». Pruebe con otra palabra.');
  await searchField(page).fill('certificado digital');
  await expect(status).toHaveText(/^\d+ resultados? para «certificado digital»\.$/);
  await expect(page).toHaveURL(/buscar\.html\?q=certificado\+digital$/);

  const results = page.getByRole('main').getByRole('list');
  await expect(results.locator('mark').first()).toHaveText(/certificado/i);
  await results.getByRole('link', { name: 'Certificado digital', exact: true }).click();

  await expect(page).toHaveURL(/\/manual\/configurar-la-empresa\.html#certificado-digital$/);
  await expect(
    page.getByRole('heading', { level: 2, name: 'Certificado digital' }),
  ).toBeInViewport();
});

test('opens the web manual from the top bar of the panel in a new tab', async ({
  page,
  context,
}) => {
  await signInAt(page, '/');

  const [manual] = await Promise.all([
    context.waitForEvent('page'),
    page.getByRole('banner').getByRole('link', { name: /Ayuda/ }).click(),
  ]);

  await expect(manual).toHaveURL(/\/manual\/index\.html$/);
  await expect(title(manual)).toHaveText('Manual de uso de ImpiFact');
});

test('uses the theme chosen in the panel and switches it', async ({ page }) => {
  await page.goto(START);
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'light');

  await page.getByRole('button', { name: 'Activar modo oscuro' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');

  // Same preference as the panel (same origin and key), so a reload or the panel keep the choice.
  await page.reload();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await expect(page.getByRole('button', { name: 'Activar modo claro' })).toBeVisible();
  expect(await page.evaluate(() => localStorage.getItem('impifact.theme'))).toBe('dark');
});

const AXE_PAGES = [
  ['the start page', START],
  ['a page with a table', '/manual/introduccion.html'],
  ['a page with notes and warnings', '/manual/configurar-la-empresa.html'],
  ['the search results', '/manual/buscar.html?q=factura'],
] as const;

for (const [name, url] of AXE_PAGES) {
  test(`has no serious accessibility violations in either theme: ${name}`, async ({ page }) => {
    await page.goto(url);
    if (url.includes('?q=')) {
      await expect(page.getByRole('status')).toHaveText(/resultados/);
    }

    expect(await seriousViolationsInBothThemes(page)).toEqual({ light: [], dark: [] });
  });
}

test('fits a phone screen: no sideways scroll, contents behind a button, tables scroll alone', async ({
  page,
}) => {
  await page.setViewportSize({ width: 360, height: 740 });
  await page.goto(START);
  const pages = await page
    .locator('#indice a[href$=".html"]')
    .evaluateAll((links) => links.map((link) => link.getAttribute('href') ?? ''));
  expect(pages.length).toBeGreaterThan(10);

  for (const file of [...pages, 'buscar.html?q=factura']) {
    await page.goto(`/manual/${file}`);
    const overflow = await page.evaluate(
      () => document.documentElement.scrollWidth - document.documentElement.clientWidth,
    );
    expect(overflow, file).toBeLessThanOrEqual(0);
  }

  await page.goto('/manual/introduccion.html');
  const menu = page.getByRole('button', { name: 'Contenido' });
  await expect(contents(page)).toBeHidden();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await menu.click();
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await expect(contents(page)).toBeVisible();
  await contents(page).getByRole('link', { name: 'Requisitos' }).focus();
  await page.keyboard.press('Escape');
  await expect(contents(page)).toBeHidden();
  await expect(menu).toBeFocused();

  const table = page.getByRole('region', { name: 'Tabla: Quién hace qué' });
  expect(await table.evaluate((element) => element.scrollWidth > element.clientWidth)).toBeTruthy();
  await table.focus();
  await expect(table).toBeFocused();
});

test('runs under the content security policy of the panel image without violations', async ({
  page,
}) => {
  // The same policy nginx sends (docker/nginx/security-headers.inc.template), with a fixed nonce: ng serve sends none.
  const template = readFileSync(
    path.join(__dirname, '..', 'docker', 'nginx', 'security-headers.inc.template'),
    'utf8',
  );
  const policy = /add_header Content-Security-Policy "([^"]+)"/.exec(template)?.[1] ?? '';
  expect(policy).toContain("script-src 'self'");
  const csp = policy.replaceAll('$request_id', 'bWFudWFs').replace('${IMPIFACT_API_ORIGIN}', '');
  await page.route('**/manual/**', async (route) => {
    const response = await route.fetch();
    await route.fulfill({
      response,
      headers: { ...response.headers(), 'content-security-policy': csp },
    });
  });
  await page.addInitScript(() => {
    const target = window as unknown as CspWindow;
    target.cspViolations = [];
    document.addEventListener('securitypolicyviolation', (event) =>
      target.cspViolations.push(`${event.violatedDirective} ${event.blockedURI}`),
    );
  });

  await page.goto(START);
  await page.getByRole('button', { name: 'Activar modo oscuro' }).click();
  await expect(page.locator('html')).toHaveAttribute('data-theme', 'dark');
  await searchField(page).fill('factura');
  await searchField(page).press('Enter');
  await expect(page.getByRole('status')).toHaveText(/resultados para «factura»/);
  await page.getByRole('main').getByRole('list').getByRole('link').first().click();
  await expect(page).toHaveURL(/\/manual\/[a-z-]+\.html/);
  await expect(title(page)).toBeVisible();

  expect(await page.evaluate(() => (window as unknown as CspWindow).cspViolations)).toEqual([]);
});
