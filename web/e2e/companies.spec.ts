import { Page, Request, expect, test } from '@playwright/test';
import { seriousViolations } from './support/axe';
import { COMPANIES, EMPTY_SETUP_STATUS, USER, mockApi } from './support/mock-api';
import { pickOption } from './support/select';

// Configuración de la empresa y asistente de paso a producción (feature-companies) contra la Api simulada. Con una
// sola empresa, queda activa al entrar. Nada de esto llama a la DIAN: todas las respuestas son simuladas.

const COMPANY = COMPANIES[0]!;
const NIT = '900123456';
const SECRET = 'clave-secreta-del-p12';
const CERTIFICATE = {
  id: 'cert-1',
  name: 'acme.p12',
  subject: 'CN=ACME SAS',
  issuer: 'CN=GSE CA',
  expiration_date: '2027-06-30',
  certificate_days_left: 225,
  is_active: true,
};

function problem(status: number, code: string, message: string, errors?: object) {
  return {
    status,
    contentType: 'application/problem+json',
    body: JSON.stringify({ status, code, message, correlation_id: 'e2e', errors }),
  };
}

/** Estado del paso a producción con el certificado vigente. */
const WITH_CERTIFICATE = { ...EMPTY_SETUP_STATUS, certificate_valid: true };

async function signInAt(
  page: Page,
  path: string,
  certificates: unknown[] = [CERTIFICATE],
  readiness: object = WITH_CERTIFICATE,
) {
  await mockApi(page, { companies: [COMPANY] });
  await page.route(`**/api/v1/companies/${NIT}/certificates`, (route) =>
    route.fulfill({ json: { success: true, certificates } }),
  );
  await page.route(`**/api/v1/companies/${NIT}/setup-status`, (route) =>
    route.fulfill({ json: readiness }),
  );
  await page.goto(`/login?returnUrl=${encodeURIComponent(path)}`);
  await page.getByLabel('Correo electrónico').fill(USER.email);
  await page.getByLabel('Contraseña').fill(USER.password);
  await page.getByRole('button', { name: 'Ingresar' }).click();
}

test('the company data form shows a server field error and then saves', async ({ page }) => {
  const bodies: unknown[] = [];
  await signInAt(page, '/empresa');
  await expect(page).toHaveURL(`/empresas/${COMPANY}/datos`);
  await page.route(`**/api/v1/companies/${NIT}/7`, (route) => {
    bodies.push(route.request().postDataJSON());
    return bodies.length === 1
      ? route.fulfill(
          problem(422, 'validation.failed', 'Los datos no son válidos.', {
            email: ['El email ya está en uso por otra empresa.'],
          }),
        )
      : route.fulfill({ json: { success: true, company: { business_name: 'Acme SAS' } } });
  });

  await expect(page.getByRole('heading', { level: 2, name: 'Datos de la empresa' })).toBeVisible();
  await expect(page.getByLabel('Razón social')).toHaveValue('Acme SAS');
  expect(await seriousViolations(page)).toEqual([]);

  // Las listas cortas son ui-select de Optimus: el vacío muestra «Seleccione una opción».
  const regime = page.getByRole('combobox', { name: 'Régimen' });
  await expect(regime).toHaveText('Seleccione una opción');
  await pickOption(
    page,
    page.getByRole('combobox', { name: 'Tipo de organización' }),
    'Persona Jurídica y asimiladas',
  );
  await pickOption(page, regime, 'Responsable de IVA');
  await page.getByRole('checkbox', { name: 'O-13 Gran contribuyente' }).check();
  // Primero el departamento; luego el municipio se busca en el Api entre los de ese departamento.
  const municipality = page.getByRole('combobox', { name: 'Municipio', exact: true });
  await expect(page.getByText('Seleccione primero el departamento.')).toBeVisible();
  // S9: el municipio está bloqueado hasta que se elige el departamento.
  await expect(municipality).toHaveAttribute('aria-disabled', 'true');
  // El departamento también se busca escribiendo, sin importar tildes ni mayúsculas.
  const department = page.getByRole('combobox', { name: 'Departamento', exact: true });
  await department.click();
  await page.getByRole('searchbox').fill('cauca');
  await expect(page.getByRole('listbox').getByRole('option')).toHaveText([
    'Cauca',
    'Valle del Cauca',
  ]);
  await page.getByRole('option', { name: 'Cauca', exact: true }).click();
  await expect(department).toHaveText('Cauca');
  await expect(municipality).toHaveAttribute('aria-disabled', 'false');
  await pickOption(page, municipality, 'Popayán', 'popa');
  await page.getByLabel('Dirección').fill('Calle 1 # 2-3');
  // El teléfono solo admite dígitos.
  await page.getByLabel('Teléfono').pressSequentially('601-123 4567');
  await expect(page.getByLabel('Teléfono')).toHaveValue('6011234567');
  await page.getByLabel('Correo electrónico').fill('facturas@acme.test');
  await page.getByLabel('Matrícula mercantil').fill('12345-67');
  await page.getByRole('button', { name: 'Guardar' }).click();

  await expect(page.getByText('El email ya está en uso por otra empresa.')).toBeVisible();
  await expect(page.getByLabel('Correo electrónico')).toHaveAttribute('aria-invalid', 'true');
  expect(bodies[0]).toMatchObject({ type_liability_ids: [7], municipality_id: 362 });

  await page.getByLabel('Correo electrónico').fill('otra@acme.test');
  await page.getByRole('button', { name: 'Guardar' }).click();
  await expect(page.getByText('Los cambios se guardaron.')).toBeVisible();
});

test('the company data form starts with the data the API has saved', async ({ page }) => {
  await signInAt(page, '/empresa');
  await expect(page).toHaveURL(`/empresas/${COMPANY}/datos`);
  await page.route(`**/api/v1/companies/${NIT}`, (route) =>
    route.fulfill({
      json: {
        identification_number: NIT,
        dv: '7',
        business_name: 'Acme SAS',
        type_document_identification_id: 6,
        type_organization_id: 1,
        type_regime_id: 1,
        type_liability_ids: [7],
        municipality_id: 149,
        address: 'Calle 1 # 2-3',
        phone: '6011234567',
        email: 'facturas@acme.test',
        merchant_registration: '12345-67',
      },
    }),
  );
  await page.reload();

  await expect(page.getByLabel('Dirección')).toHaveValue('Calle 1 # 2-3');
  await expect(page.getByLabel('Correo electrónico')).toHaveValue('facturas@acme.test');
  await expect(page.getByRole('combobox', { name: 'Tipo de identificación' })).toHaveText('NIT');
  await expect(page.getByRole('combobox', { name: 'Régimen' })).toHaveText('Responsable de IVA');
  await expect(page.getByRole('checkbox', { name: 'O-13 Gran contribuyente' })).toBeChecked();
  // El departamento sale del municipio guardado.
  await expect(page.getByRole('combobox', { name: 'Departamento', exact: true })).toHaveText(
    'Bogotá',
  );
  await expect(page.getByRole('combobox', { name: 'Municipio', exact: true })).toHaveText(
    'Bogotá, D.C.',
  );
});

test('every company field explains what to write in a tooltip', async ({ page }) => {
  await signInAt(page, '/empresa');
  await expect(page).toHaveURL(`/empresas/${COMPANY}/datos`);

  const help = page.getByRole('button', { name: 'Ayuda sobre Matrícula mercantil' });
  await help.focus();
  const tooltip = page.getByRole('tooltip').filter({ hasText: 'Cámara de Comercio' });
  await expect(tooltip).toBeVisible();
  await expect(tooltip).toContainText('escriba 0000000-00');
  await page.keyboard.press('Escape');
  await expect(tooltip).toBeHidden();
  await expect(page.getByLabel('Matrícula mercantil')).toHaveAccessibleDescription(
    /Cámara de Comercio/,
  );
});

test('the software screen never shows the PIN and keeps it when left empty', async ({ page }) => {
  const bodies: unknown[] = [];
  await signInAt(page, `/empresas/${COMPANY}/software`);
  await expect(page).toHaveURL(`/empresas/${COMPANY}/software`);
  const software = {
    document_kind: 1,
    type_environment_id: 2,
    identifier: 'soft-123',
    url: 'https://vpfe-hab.dian.gov.co/WcfDianCustomerServices.svc',
    test_set_id: 'set-abc',
    has_pin: true,
  };
  await page.route(`**/api/v1/companies/${NIT}/software`, (route) => {
    if (route.request().method() === 'PUT') {
      bodies.push(route.request().postDataJSON());
    }
    return route.fulfill({ json: { success: true, software: [software] } });
  });
  await page.reload();

  const table = page.getByRole('table', { name: 'Software registrado' });
  await expect(table.getByText('PIN configurado')).toBeVisible();
  await expect(
    page.getByRole('textbox', { name: 'Identificador del software', exact: true }),
  ).toHaveValue('soft-123');
  await expect(page.getByRole('textbox', { name: 'PIN del software' })).toHaveValue('');
  expect(await seriousViolations(page)).toEqual([]);

  await page
    .getByRole('textbox', { name: 'Identificador del set de pruebas (TestSetId)' })
    .fill('set-new');
  await page.getByRole('button', { name: 'Guardar', exact: true }).click();

  await expect(page.getByText('Los cambios se guardaron.')).toBeVisible();
  expect(bodies).toEqual([{ test_set_id: 'set-new' }]);
});

test('the certificate upload sends the password once and never shows it', async ({ page }) => {
  const requests: Request[] = [];
  const logs: string[] = [];
  page.on('request', (request) => requests.push(request));
  page.on('console', (message) => logs.push(message.text()));
  await signInAt(page, `/empresas/${COMPANY}/certificado`);
  await page.route(`**/api/v1/companies/${NIT}/certificate`, (route) =>
    route.fulfill({
      json: {
        success: true,
        certificate_days_left: 365,
        certificate: { ...CERTIFICATE, id: 'cert-2', certificate_days_left: 365 },
      },
    }),
  );

  await expect(page.getByText('225 días restantes')).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);
  const password = page.getByLabel('Contraseña del certificado');
  await expect(password).toHaveAttribute('type', 'password');
  // ui-file-upload: el botón «Seleccionar archivo» abre el diálogo; su input oculto recibe el archivo.
  await expect(
    page.getByRole('button', { name: 'Archivo del certificado Seleccionar archivo' }),
  ).toBeVisible();
  await page.locator('ui-file-upload input[type="file"]').setInputFiles({
    name: 'acme.p12',
    mimeType: 'application/x-pkcs12',
    buffer: Buffer.from('PFX-BYTES'),
  });
  await password.fill(SECRET);
  await page.getByRole('button', { name: 'Cargar certificado' }).click();

  await expect(page.getByText('El certificado se cargó. Vence en 365 días.')).toBeVisible();
  await expect(password).toHaveValue('');
  await expect(page.getByText('Ningún archivo seleccionado')).toBeVisible();
  expect(await page.content()).not.toContain(SECRET);
  expect(logs.join('\n')).not.toContain(SECRET);
  const withSecret = requests.filter((request) => request.postData()?.includes(SECRET));
  expect(
    withSecret.map((request) => `${request.method()} ${new URL(request.url()).pathname}`),
  ).toEqual([`PUT /api/v1/companies/${NIT}/certificate`]);
  expect(withSecret[0]!.postDataJSON()).toEqual({
    certificate: Buffer.from('PFX-BYTES').toString('base64'),
    password: SECRET,
  });
});

test('the production wizard steps follow what the API reports', async ({ page }) => {
  await signInAt(page, '/empresa/produccion', [], EMPTY_SETUP_STATUS);
  await expect(page).toHaveURL(`/empresas/${COMPANY}/produccion`);

  const steps = page.getByRole('list', { name: 'Pasos del paso a producción' });
  const step = (title: string) =>
    steps.getByRole('listitem').filter({ has: page.getByRole('heading', { name: title }) });
  await expect(step('Certificado digital').getByText('Pendiente', { exact: true })).toBeVisible();
  await expect(step('Set de pruebas de la DIAN').getByText('Bloqueado')).toBeVisible();
  await expect(step('Producción').getByText('Bloqueado')).toBeVisible();
  await expect(step('Datos de la empresa').getByText('Pendiente', { exact: true })).toBeVisible();
  await expect(page.getByText('Sin verificar')).toHaveCount(0);
  expect(await seriousViolations(page)).toEqual([]);

  await page.unroute(`**/api/v1/companies/${NIT}/certificates`);
  await page.route(`**/api/v1/companies/${NIT}/certificates`, (route) =>
    route.fulfill({ json: { success: true, certificates: [CERTIFICATE] } }),
  );
  await page.unroute(`**/api/v1/companies/${NIT}/setup-status`);
  await page.route(`**/api/v1/companies/${NIT}/setup-status`, (route) =>
    route.fulfill({ json: WITH_CERTIFICATE }),
  );
  await page.getByRole('button', { name: 'Volver a revisar' }).click();

  await expect(step('Certificado digital').getByText('Completo')).toBeVisible();
  await expect(
    step('Set de pruebas de la DIAN').getByText('Sin resultado de la DIAN todavía.'),
  ).toBeVisible();
  await expect(
    step('Set de pruebas de la DIAN').getByRole('button', { name: 'Enviar factura de prueba' }),
  ).toBeDisabled();
});

test('switching to production requires an explicit confirmation', async ({ page }) => {
  const bodies: unknown[] = [];
  // Como el Api, el estado del paso a producción trae el ambiente guardado: después del cambio, la factura en
  // producción. Una lectura que devolviera el ambiente viejo borraría «En producción» (era la causa de la falla).
  let environments = WITH_CERTIFICATE.environments;
  await signInAt(page, `/empresas/${COMPANY}/produccion`);
  await page.route(`**/api/v1/companies/${NIT}/setup-status`, (route) =>
    route.fulfill({ json: { ...WITH_CERTIFICATE, environments } }),
  );
  await page.route(`**/api/v1/companies/${NIT}/environment`, (route) => {
    bodies.push(route.request().postDataJSON());
    environments = environments.map((entry) =>
      entry.document_kind === 1 ? { ...entry, type_environment_id: 1 } : entry,
    );
    return route.fulfill({
      json: { success: true, environments: [{ document_kind: 1, type_environment_id: 1 }] },
    });
  });

  await page
    .getByRole('button', { name: 'Pasar a producción: Factura electrónica y notas' })
    .click();
  const dialog = page.getByRole('dialog', { name: 'Confirmar el paso a producción' });
  await expect(dialog.getByText(/efecto fiscal real ante la DIAN/)).toBeVisible();
  expect(await seriousViolations(page)).toEqual([]);
  const confirm = dialog.getByRole('button', { name: 'Pasar a producción' });
  await expect(confirm).toBeDisabled();

  await dialog.getByRole('button', { name: 'Cancelar' }).click();
  await expect(dialog).toBeHidden();
  expect(bodies).toEqual([]);

  await page
    .getByRole('button', { name: 'Pasar a producción: Factura electrónica y notas' })
    .click();
  await dialog.getByRole('checkbox').check();
  // Después de guardar, el panel vuelve a leer el estado del paso a producción: se espera esa lectura.
  const reload = page.waitForResponse(
    (response) =>
      response.url().endsWith(`/api/v1/companies/${NIT}/setup-status`) &&
      response.request().method() === 'GET',
  );
  await confirm.click();
  await reload;

  await expect(page.getByText('En producción', { exact: true })).toBeVisible();
  expect(bodies).toEqual([{ type_environment_id: 1 }]);
});
