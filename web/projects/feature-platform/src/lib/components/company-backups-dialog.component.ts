import { DOCUMENT } from '@angular/common';
import { HttpContext } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  model,
  signal,
  untracked,
} from '@angular/core';
import {
  Api,
  BackupResponse,
  downloadPlatformCompanyBackup,
  listPlatformCompanyBackups,
  requestPlatformCompanyBackup,
} from '@impifact/api';
import { AppError, FileDownloads, SKIP_ERROR_TOAST, ToastStore } from '@impifact/core';
import {
  BadgeComponent,
  ButtonComponent,
  DialogComponent,
  LoadingComponent,
  UiBadgeTone,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { platformText } from '../platform-i18n';

/** Company whose backups the dialog shows. */
export interface BackupsCompany {
  nit: string;
  name: string;
}

/** How often the list is asked again while a backup is pending or in progress. */
export const PLATFORM_BACKUPS_POLL_MS = 5_000;

const DATE_TIME = new Intl.DateTimeFormat('es-CO', {
  day: 'numeric',
  month: 'short',
  year: 'numeric',
  hour: 'numeric',
  minute: '2-digit',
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

const QUIET = () => new HttpContext().set(SKIP_ERROR_TOAST, true);

/**
 * Dialog of the backups of one company for the platform (phase 7b, T7): opened from the «Acciones» menu of
 * `/plataforma/empresas`, «Generar respaldo» requests one (`requestPlatformCompanyBackup`) and the list
 * (`listPlatformCompanyBackups`) shows each one with its status, size and date, with the download of the ready ZIPs
 * (with the session's token). While one is pending the list refreshes by itself every 5 s, without a «Recargar» button,
 * and stops when the dialog closes. Opening it with `generate` requests a backup right away.
 */
@Component({
  selector: 'feat-company-backups-dialog',
  imports: [TranslocoPipe, BadgeComponent, ButtonComponent, DialogComponent, LoadingComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-dialog
      [header]="header()"
      [closeLabel]="'platform.common.close' | transloco"
      [(visible)]="visible"
    >
      <div class="backups-body">
        <p class="backups-lead">{{ 'platform.backups.description' | transloco }}</p>
        <p class="ui-visually-hidden" role="status">{{ announcement() }}</p>
        @if (status() === 'loading') {
          <ui-loading [label]="'platform.common.loading' | transloco" />
        } @else if (status() === 'error') {
          <p class="backups-error" role="alert">{{ 'platform.backups.loadError' | transloco }}</p>
        } @else if (items().length === 0) {
          <p class="backups-muted">{{ 'platform.backups.empty' | transloco }}</p>
        } @else {
          <ul class="backups-list" [attr.aria-label]="'platform.backups.caption' | transloco">
            @for (item of items(); track item.id) {
              <li class="backups-item">
                <div class="backups-item-text">
                  <span class="backups-date">{{ dateTime(item.created_at) }}</span>
                  <span class="backups-meta">
                    <ui-badge [tone]="tone(item)">{{ statusLabel(item) }}</ui-badge>
                    <span>{{ kindLabel(item) }}</span>
                    @if (size(item); as size) {
                      <span>{{ size }}</span>
                    }
                  </span>
                </div>
                @if (item.status === 'ready') {
                  <ui-button
                    variant="ghost"
                    size="small"
                    [label]="'platform.backups.download' | transloco"
                    [ariaLabel]="downloadName(item)"
                    [loading]="downloadingId() === item.id"
                    [disabled]="downloadingId() !== null"
                    (pressed)="download(item)"
                  />
                }
              </li>
            }
          </ul>
        }
      </div>
      <div uiDialogFooter class="backups-actions">
        <ui-button
          variant="secondary"
          [label]="'platform.common.close' | transloco"
          (pressed)="visible.set(false)"
        />
        <ui-button
          [label]="'platform.backups.generate' | transloco"
          [loading]="requesting()"
          [disabled]="hasActive() || status() !== 'ready'"
          (pressed)="generate()"
        />
      </div>
    </ui-dialog>
  `,
  styles: `
    .backups-body {
      display: flex;
      flex-direction: column;
      gap: var(--if-space-3);
      min-inline-size: min(100%, 28rem);
    }
    .backups-lead,
    .backups-error,
    .backups-muted {
      margin: 0;
    }
    .backups-muted {
      color: var(--if-color-text-muted);
    }
    .backups-error {
      color: var(--if-color-danger);
    }
    .backups-list {
      display: flex;
      flex-direction: column;
      gap: var(--if-space-2);
      margin: 0;
      padding: 0;
      list-style: none;
    }
    .backups-item {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      justify-content: space-between;
      gap: var(--if-space-2);
      padding-block: var(--if-space-2);
      border-block-end: 1px solid var(--if-color-border-subtle);
    }
    .backups-item-text {
      display: flex;
      flex-direction: column;
      gap: var(--if-space-1);
    }
    .backups-date {
      font-weight: var(--if-font-weight-medium);
    }
    .backups-meta {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--if-space-2);
      color: var(--if-color-text-muted);
      font-size: var(--if-font-size-sm);
    }
    .backups-actions {
      display: flex;
      flex-wrap: wrap;
      justify-content: flex-end;
      gap: var(--if-space-2);
    }
  `,
})
export class CompanyBackupsDialogComponent {
  private readonly api = inject(Api);
  private readonly files = inject(FileDownloads);
  private readonly toasts = inject(ToastStore);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  readonly company = input<BackupsCompany | null>(null);
  /** Request a backup as soon as the dialog opens (the «Generar respaldo» row action). */
  readonly generateOnOpen = input(false);
  readonly visible = model(false);

  protected readonly items = signal<BackupResponse[]>([]);
  protected readonly hasActive = signal(false);
  protected readonly status = signal<'loading' | 'ready' | 'error'>('loading');
  protected readonly requesting = signal(false);
  protected readonly downloadingId = signal<string | null>(null);
  protected readonly announcement = signal('');

  protected readonly header = computed(() =>
    this.text('backups.title', { name: this.company()?.name ?? '' }),
  );

  private timer: ReturnType<typeof setTimeout> | null = null;
  /** Goes up on every open and close: a late answer of an earlier opening is dropped. */
  private generation = 0;

  constructor() {
    effect(() => {
      const open = this.visible();
      const company = this.company();
      untracked(() => {
        if (open && company) {
          void this.open(company);
        } else {
          this.close();
        }
      });
    });
    inject(DestroyRef).onDestroy(() => this.close());
  }

  private async open(company: BackupsCompany): Promise<void> {
    this.close();
    const mine = this.generation;
    this.items.set([]);
    this.hasActive.set(false);
    this.announcement.set('');
    this.status.set('loading');
    await this.refresh(company, mine);
    if (mine === this.generation && this.generateOnOpen() && !this.hasActive()) {
      await this.generate();
    }
    this.schedule(company, mine);
  }

  private close(): void {
    this.generation++;
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }

  private schedule(company: BackupsCompany, mine: number): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
    if (mine !== this.generation || !this.hasActive()) {
      return;
    }
    this.timer = setTimeout(() => {
      this.timer = null;
      if (this.document.visibilityState === 'hidden') {
        this.schedule(company, mine);
        return;
      }
      void this.refresh(company, mine).finally(() => this.schedule(company, mine));
    }, PLATFORM_BACKUPS_POLL_MS);
  }

  private async refresh(company: BackupsCompany, mine: number): Promise<void> {
    try {
      const list = await firstValueFrom(
        this.api.invoke(listPlatformCompanyBackups, { nit: company.nit }, QUIET()),
      );
      if (mine !== this.generation) {
        return;
      }
      const before = new Map(this.items().map((item) => [item.id, item.status]));
      const items = list.items ?? [];
      for (const item of items) {
        const was = before.get(item.id);
        if ((was === 'pending' || was === 'processing') && item.status !== was) {
          this.announcement.set(
            this.text(
              item.status === 'ready' ? 'backups.announce.ready' : 'backups.announce.failed',
            ),
          );
        }
      }
      this.items.set(items);
      this.hasActive.set(list.has_active ?? false);
      this.status.set('ready');
    } catch {
      if (mine === this.generation && this.status() === 'loading') {
        this.status.set('error');
      }
    }
  }

  protected async generate(): Promise<void> {
    const company = this.company();
    if (!company) {
      return;
    }
    const mine = this.generation;
    this.requesting.set(true);
    try {
      const backup = await firstValueFrom(
        this.api.invoke(requestPlatformCompanyBackup, { nit: company.nit }, QUIET()),
      );
      if (mine === this.generation) {
        this.items.set([backup, ...this.items()]);
        this.hasActive.set(true);
        this.toasts.show({
          kind: 'success',
          text: this.text('backups.requested', { name: company.name }),
        });
        this.schedule(company, mine);
      }
    } catch (error) {
      const pending = error instanceof AppError && error.status === 409;
      this.toasts.show({
        kind: 'error',
        text: pending ? this.text('backups.pending') : this.errorText(error),
        correlationId: error instanceof AppError ? error.correlationId : null,
      });
      if (pending) {
        await this.refresh(company, mine);
        this.schedule(company, mine);
      }
    } finally {
      this.requesting.set(false);
    }
  }

  protected async download(item: BackupResponse): Promise<void> {
    const company = this.company();
    if (!company || !item.id) {
      return;
    }
    this.downloadingId.set(item.id);
    try {
      await this.files.download(
        downloadPlatformCompanyBackup.PATH.replace(
          '{nit}',
          encodeURIComponent(company.nit),
        ).replace('{id}', encodeURIComponent(item.id)),
        'respaldo.zip',
      );
    } catch (error) {
      this.toasts.show({
        kind: 'error',
        text: this.errorText(error),
        correlationId: error instanceof AppError ? error.correlationId : null,
      });
    } finally {
      this.downloadingId.set(null);
    }
  }

  protected statusLabel(item: BackupResponse): string {
    return this.text(`backups.status.${item.status ?? 'pending'}`);
  }

  protected tone(item: BackupResponse): UiBadgeTone {
    return STATUS_TONES[item.status ?? ''] ?? 'neutral';
  }

  protected kindLabel(item: BackupResponse): string {
    return this.text(
      item.kind === 'scheduled' ? 'backups.kinds.scheduled' : 'backups.kinds.manual',
    );
  }

  protected dateTime(value: string | null | undefined): string {
    return value ? DATE_TIME.format(new Date(value)) : '';
  }

  /** Size in KB, MB or GB (base 1024); null while the ZIP is not ready. */
  protected size(item: BackupResponse): string | null {
    const bytes =
      item.size_bytes === null || item.size_bytes === undefined ? NaN : Number(item.size_bytes);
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

  protected downloadName(item: BackupResponse): string {
    return this.text('backups.downloadRow', { date: this.dateTime(item.created_at) });
  }

  private errorText(error: unknown): string {
    return error instanceof AppError && error.message
      ? error.message
      : this.text('common.unexpected');
  }

  private text(key: string, params?: Record<string, unknown>): string {
    return platformText(this.transloco, key, params);
  }
}
