import { HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ToastStore } from '@impifact/core';
import { fireEvent, screen, waitFor, within } from '@testing-library/angular';
import {
  expectRequest,
  problem,
  renderCompaniesRoute,
  respond,
} from '../testing/companies-testing';
import { optionNames, pickOption, stubOptimusDom } from '../testing/optimus-testing';
import { formatSize } from './company-backups.page';

const LIST = '/api/v1/backups';
const SCHEDULE = '/api/v1/backups/schedule';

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
const FAILED = {
  id: 'b3',
  status: 'failed',
  kind: 'manual',
  created_at: '2026-11-20T10:00:00Z',
  error: 'No se pudo generar el respaldo.',
  size_bytes: null,
};

const toastTexts = () =>
  TestBed.inject(ToastStore)
    .toasts()
    .map((toast) => toast.text);

beforeAll(stubOptimusDom);

async function open(items: object[] = [READY, SCHEDULED, FAILED], hasActive = false) {
  const rendered = await renderCompaniesRoute('/empresa/respaldos');
  await screen.findByRole('heading', { level: 1, name: 'Respaldos' });
  await respond(rendered.http, LIST, { items, has_active: hasActive });
  await respond(rendered.http, SCHEDULE, {
    frequency: 'weekly',
    next_run_at: '2026-11-30T05:00:00Z',
    scheduled_to_keep: 4,
    manual_retention_days: 7,
  });
  return rendered;
}

function row(table: HTMLElement, text: string): HTMLElement {
  const found = within(table).getByText(text).closest('[role="row"], tr');
  if (!found) {
    throw new Error(`No row for ${text}`);
  }
  return found as HTMLElement;
}

describe('formatSize', () => {
  it.each([
    [512, '512 B'],
    [2048, '2 KB'],
    [1_572_864, '1,5 MB'],
    ['3221225472', '3 GB'],
    [null, null],
  ])('formats %s as %s', (bytes, expected) => {
    expect(formatSize(bytes)).toBe(expected);
  });
});

describe('CompanyBackupsPage', () => {
  it('lists the backups with their status, kind, size and availability', async () => {
    await open();

    const table = await screen.findByRole('table', { name: 'Respaldos de la empresa' });
    const headers = within(table)
      .getAllByRole('columnheader')
      .map((header) => header.textContent?.trim());
    expect(headers).toEqual([
      'Solicitado',
      'Tipo',
      'Estado',
      'Tamaño',
      'Disponible hasta',
      'Acciones',
    ]);
    const ready = row(table, '1,5 MB');
    expect(within(ready).getByText('Listo')).toBeTruthy();
    expect(within(ready).getByText('Manual')).toBeTruthy();
    expect(
      within(ready).getByRole('button', { name: /^Descargar el respaldo solicitado el/ }),
    ).toBeTruthy();
    const scheduled = row(table, '2 KB');
    expect(within(scheduled).getByText('Programado')).toBeTruthy();
    expect(within(scheduled).getByText('Se conserva')).toBeTruthy();
    const failed = row(table, 'Falló');
    expect(within(failed).getByText('No se pudo generar el respaldo.')).toBeTruthy();
    expect(within(failed).queryByRole('button')).toBeNull();
    expect(screen.getByText('Próximo respaldo programado: 30 de noviembre de 2026.')).toBeTruthy();
    expect(screen.queryByRole('button', { name: /Recargar/ })).toBeNull();
  });

  it('offers Apagado, Semanal and Mensual and saves the chosen frequency', async () => {
    const { http } = await open([]);

    const frequency = await screen.findByRole('combobox', { name: 'Frecuencia' });
    expect(await optionNames(frequency)).toEqual(['Apagado', 'Semanal', 'Mensual']);
    await pickOption(frequency, 'Mensual');

    const put = await expectRequest(
      http,
      (candidate) => candidate.method === 'PUT' && candidate.url === SCHEDULE,
    );
    expect(put.request.body).toEqual({ frequency: 'monthly' });
    put.flush({ frequency: 'monthly', next_run_at: '2026-11-30T05:00:00Z' });
    await waitFor(() => expect(toastTexts()).toContain('Los respaldos se generarán cada mes.'));
  });

  it('requests a backup and shows it pending, with the generate button disabled meanwhile', async () => {
    const { http } = await open([READY]);

    fireEvent.click(screen.getByRole('button', { name: 'Generar respaldo' }));
    const post = await expectRequest(
      http,
      (candidate) => candidate.method === 'POST' && candidate.url === LIST,
    );
    post.flush(
      { id: 'b9', status: 'pending', kind: 'manual', created_at: '2026-11-29T13:00:00Z' },
      { status: 202, statusText: 'Accepted' },
    );

    const table = await screen.findByRole('table', { name: 'Respaldos de la empresa' });
    await within(table).findByText('Pendiente');
    expect(within(row(table, 'Pendiente')).getByText('En preparación')).toBeTruthy();
    expect(
      screen.getByRole('button', { name: 'Generar respaldo' }).hasAttribute('disabled') ||
        screen.getByRole('button', { name: 'Generar respaldo' }).getAttribute('aria-disabled') ===
          'true',
    ).toBe(true);
    expect(toastTexts()).toContain(
      'El respaldo quedó en preparación. Le avisaremos en la campana cuando esté listo.',
    );
    expect(screen.getByText(/La lista se actualiza sola/)).toBeTruthy();
  });

  it('explains a 409 when another backup is already pending', async () => {
    const { http } = await open([READY]);

    fireEvent.click(screen.getByRole('button', { name: 'Generar respaldo' }));
    const post = await expectRequest(
      http,
      (candidate) => candidate.method === 'POST' && candidate.url === LIST,
    );
    const { body, options } = problem(
      409,
      'backup.already_pending',
      'Ya hay un respaldo en proceso.',
    );
    post.flush(body, options);

    await waitFor(() =>
      expect(toastTexts()).toContain(
        'Ya hay un respaldo en preparación. Espere a que termine para pedir otro.',
      ),
    );
  });

  it('downloads a ready backup with the session token through HttpClient', async () => {
    const createObjectURL = vi.fn(() => 'blob:respaldo');
    const revokeObjectURL = vi.fn();
    Object.assign(URL, { createObjectURL, revokeObjectURL });
    const click = vi
      .spyOn(HTMLAnchorElement.prototype, 'click')
      .mockImplementation(() => undefined);
    const { http } = await open([READY]);

    fireEvent.click(
      await screen.findByRole('button', { name: /^Descargar el respaldo solicitado el/ }),
    );
    const download = await expectRequest(http, `${LIST}/b1/download`);
    expect(download.request.responseType).toBe('blob');
    download.flush(new Blob(['PK']), {
      headers: { 'Content-Disposition': 'attachment; filename="respaldo-900123456-20261128.zip"' },
    });

    await waitFor(() => expect(click).toHaveBeenCalled());
    expect(createObjectURL).toHaveBeenCalled();
    click.mockRestore();
  });

  it('says so when the backup expired before the download', async () => {
    URL.createObjectURL = vi.fn(() => 'blob:x');
    const { http } = await open([READY]);

    fireEvent.click(
      await screen.findByRole('button', { name: /^Descargar el respaldo solicitado el/ }),
    );
    const download = await expectRequest(http, `${LIST}/b1/download`);
    const { body, options } = problem(404, 'backup.expired', 'El respaldo ya venció.');
    download.flush(new Blob([JSON.stringify(body)], { type: 'application/problem+json' }), options);

    await waitFor(() =>
      expect(toastTexts()).toContain('Ese respaldo ya venció. Genere uno nuevo.'),
    );
    await respond(http as HttpTestingController, LIST, {
      items: [{ ...READY, status: 'expired' }],
      has_active: false,
    });
  });
});
