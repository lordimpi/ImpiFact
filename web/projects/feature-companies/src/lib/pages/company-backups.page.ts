import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
  untracked,
} from '@angular/core';
import { BackupResponse } from '@impifact/api';
import { AppError, ToastStore } from '@impifact/core';
import {
  BadgeComponent,
  ButtonComponent,
  CardComponent,
  ErrorStateComponent,
  FieldComponent,
  LoadingComponent,
  PageTitleComponent,
  SelectComponent,
  TableCellDirective,
  TableComponent,
  UiBadgeTone,
  UiTableColumn,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { companiesTableLabels, companiesText, provideCompaniesI18n } from '../companies-i18n';
import {
  BACKUP_FREQUENCIES,
  BackupFrequency,
  CompanyBackupsStore,
} from '../state/company-backups.store';

const DATE_TIME = new Intl.DateTimeFormat('es-CO', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
  timeZone: 'America/Bogota',
});

const DATE = new Intl.DateTimeFormat('es-CO', {
  day: 'numeric',
  month: 'long',
  year: 'numeric',
  timeZone: 'America/Bogota',
});

const NUMBER = new Intl.NumberFormat('es-CO', { maximumFractionDigits: 1 });

const STATUS_TONES: Record<string, UiBadgeTone> = {
  pending: 'info',
  processing: 'info',
  ready: 'success',
  failed: 'danger',
  expired: 'neutral',
};

/** Size of a file in B, KB, MB or GB (base 1024), with Colombian number format. */
export function formatSize(raw: number | string | null | undefined): string | null {
  const bytes = raw === null || raw === undefined || raw === '' ? NaN : Number(raw);
  if (!Number.isFinite(bytes)) {
    return null;
  }
  const units = ['B', 'KB', 'MB', 'GB'];
  let value = bytes;
  let unit = 0;
  while (value >= 1024 && unit < units.length - 1) {
    value /= 1024;
    unit++;
  }
  return `${NUMBER.format(value)} ${units[unit]}`;
}

/**
 * Page `/empresa/respaldos` (phase 7b, T7, S6.1), for whoever configures the company: the recent backups of the active
 * company with their status, size and dates, «Generar respaldo», the schedule selector (Apagado, Semanal, Mensual) and
 * the download of each ready ZIP with the session's token. While one is pending the list refreshes by itself (no
 * «Recargar» button) and a polite live region says when it is ready or failed. The ZIP carries the documents and the
 * data of the company without secrets; the page says so.
 */
@Component({
  selector: 'feat-company-backups-page',
  imports: [
    TranslocoPipe,
    BadgeComponent,
    ButtonComponent,
    CardComponent,
    ErrorStateComponent,
    FieldComponent,
    LoadingComponent,
    PageTitleComponent,
    SelectComponent,
    TableComponent,
    TableCellDirective,
  ],
  providers: [provideCompaniesI18n(), CompanyBackupsStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './company-backups.page.html',
  styleUrl: './company-backups.page.css',
})
export class CompanyBackupsPage {
  protected readonly store = inject(CompanyBackupsStore);
  private readonly toasts = inject(ToastStore);
  private readonly transloco = inject(TranslocoService);

  /** Text of the polite live region: the last change the polling found. */
  protected readonly announcement = signal('');
  private previous = new Map<string, string>();

  protected readonly columns = computed<UiTableColumn[]>(() => [
    { key: 'created_at', header: this.text('backups.list.requested') },
    { key: 'kind', header: this.text('backups.list.kind') },
    { key: 'status', header: this.text('backups.list.status'), nowrap: true },
    { key: 'size', header: this.text('backups.list.size'), align: 'end', nowrap: true },
    { key: 'expires_at', header: this.text('backups.list.expires') },
    { key: 'actions', header: this.text('backups.list.actions') },
  ]);

  protected readonly tableLabels = computed(() => ({
    ...companiesTableLabels(this.transloco),
    emptyTitle: this.text('backups.list.empty'),
    errorTitle: this.text('backups.list.loadError'),
  }));

  protected readonly frequencyOptions = computed(() =>
    BACKUP_FREQUENCIES.map((id) => ({ id, name: this.text(`backups.schedule.options.${id}`) })),
  );

  protected readonly frequency = computed<BackupFrequency>(() => {
    const value = this.store.schedule()?.frequency;
    return (BACKUP_FREQUENCIES as readonly string[]).includes(value ?? '')
      ? (value as BackupFrequency)
      : 'off';
  });

  protected readonly nextRun = computed(() => {
    const next = this.store.schedule()?.next_run_at;
    return next && this.frequency() !== 'off'
      ? this.text('backups.schedule.next', { date: DATE.format(new Date(next)) })
      : this.text('backups.schedule.offHint');
  });

  protected readonly trackById = (_: number, row: BackupResponse) => row.id;

  constructor() {
    void this.store.start();
    effect(() => {
      const items = this.store.items();
      untracked(() => this.announceChanges(items));
    });
  }

  protected async generate(): Promise<void> {
    try {
      await this.store.request();
      this.toasts.show({ kind: 'success', text: this.text('backups.requested') });
    } catch (error) {
      this.fail(
        error,
        error instanceof AppError && error.status === 409 ? 'backups.errors.pending' : null,
      );
    }
  }

  protected async onFrequency(value: string): Promise<void> {
    const frequency = value as BackupFrequency;
    if (frequency === this.frequency()) {
      return;
    }
    try {
      await this.store.setFrequency(frequency);
      this.toasts.show({ kind: 'success', text: this.text(`backups.schedule.saved.${frequency}`) });
    } catch (error) {
      this.fail(error, null);
    }
  }

  protected async download(row: BackupResponse): Promise<void> {
    try {
      await this.store.download(row);
    } catch (error) {
      const code = error instanceof AppError ? error.code : null;
      this.fail(error, code === 'backup.expired' ? 'backups.errors.expired' : null);
      if (code === 'backup.expired') {
        void this.store.retry();
      }
    }
  }

  protected statusLabel(row: BackupResponse): string {
    return this.text(`backups.status.${row.status ?? 'pending'}`);
  }

  protected statusTone(row: BackupResponse): UiBadgeTone {
    return STATUS_TONES[row.status ?? ''] ?? 'neutral';
  }

  protected kindLabel(row: BackupResponse): string {
    return this.text(row.kind === 'scheduled' ? 'backups.kinds.scheduled' : 'backups.kinds.manual');
  }

  protected dateTime(value: string | null | undefined): string {
    return value ? DATE_TIME.format(new Date(value)) : '';
  }

  protected size(row: BackupResponse): string {
    return formatSize(row.size_bytes) ?? '—';
  }

  /** Expiry of a manual one, «Se conserva» for a scheduled one, a dash while it is not ready. */
  protected expiry(row: BackupResponse): string {
    if (row.status === 'ready' && row.kind === 'scheduled') {
      return this.text('backups.list.kept');
    }
    return row.expires_at ? this.dateTime(row.expires_at) : '—';
  }

  protected isActive(row: BackupResponse): boolean {
    return row.status === 'pending' || row.status === 'processing';
  }

  protected downloadName(row: BackupResponse): string {
    return this.text('backups.list.downloadRow', { date: this.dateTime(row.created_at) });
  }

  /** Announces each backup that went from pending or in progress to ready or failed since the last list. */
  private announceChanges(items: readonly BackupResponse[]): void {
    for (const item of items) {
      const before = this.previous.get(item.id ?? '');
      if ((before === 'pending' || before === 'processing') && !this.isActive(item)) {
        this.announcement.set(
          this.text(item.status === 'ready' ? 'backups.announce.ready' : 'backups.announce.failed'),
        );
      }
    }
    this.previous = new Map(items.map((item) => [item.id ?? '', item.status ?? '']));
  }

  private fail(error: unknown, key: string | null): void {
    this.toasts.show({
      kind: 'error',
      text: key
        ? this.text(key)
        : error instanceof AppError && error.message
          ? error.message
          : this.text('common.errors.unexpected'),
      correlationId: error instanceof AppError ? error.correlationId : null,
    });
  }

  protected text(key: string, params?: Record<string, unknown>): string {
    return companiesText(this.transloco, key, params);
  }
}
