import { ChangeDetectionStrategy, Component, computed, inject } from '@angular/core';
import { PlatformRecentError } from '@impifact/api';
import {
  BadgeComponent,
  CardActionsDirective,
  CardComponent,
  ErrorStateComponent,
  LoadingComponent,
  PageTitleComponent,
  StatComponent,
  TableCellDirective,
  TableComponent,
  UiBadgeTone,
  UiTableColumn,
  UiTableLabels,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { platformText, providePlatformI18n } from '../platform-i18n';
import { PlatformMonitoringStore } from '../state/platform-monitoring.store';

const ZONE = 'America/Bogota';
const TIME = new Intl.DateTimeFormat('es-CO', { timeStyle: 'medium', timeZone: ZONE });
const DATE_TIME = new Intl.DateTimeFormat('es-CO', {
  dateStyle: 'medium',
  timeStyle: 'short',
  timeZone: ZONE,
});
const NUMBER = new Intl.NumberFormat('es-CO');

/** Tipos de mensaje del outbox con nombre en el panel; otro tipo se muestra tal cual llega. */
const OUTBOX_TYPES: readonly string[] = [
  'BuildDocumentXml',
  'SendDocumentToDian',
  'PollDianStatus',
  'SendDocumentBatchToDian',
  'PollDocumentBatchStatus',
  'SendEmail',
  'RenderPdf',
  'SendNoticeEmail',
  'SendPasswordResetEmail',
  'RegeneratePdf',
  'RegenerateAttachedDocument',
];

const DIAN_TONES: Record<string, UiBadgeTone> = {
  ok: 'success',
  degraded: 'danger',
  unknown: 'neutral',
};

/** One card of the page: a label, the value and an optional hint, already in Spanish. */
interface MonitoringStat {
  label: string;
  value: string;
  hint?: string;
}

/**
 * Página `/plataforma/monitoreo`: el estado de la DIAN según las llamadas guardadas de la última hora, la cola de
 * envíos (outbox, documentos y lotes que esperan a la DIAN) y los 20 errores recientes de todas las empresas
 * (`getPlatformMonitoring`). Se actualiza sola cada 60 s, sin botón para recargar, y dice la hora de la última
 * actualización. Si una actualización falla, los datos anteriores se quedan con un aviso y se intenta de nuevo en el
 * siguiente ciclo.
 */
@Component({
  selector: 'feat-platform-monitoring-page',
  imports: [
    BadgeComponent,
    CardActionsDirective,
    CardComponent,
    ErrorStateComponent,
    LoadingComponent,
    PageTitleComponent,
    StatComponent,
    TableCellDirective,
    TableComponent,
    TranslocoPipe,
  ],
  providers: [providePlatformI18n(), PlatformMonitoringStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './platform-monitoring.page.html',
  styleUrls: ['./platform-page.css', './platform-monitoring.page.css'],
})
export class PlatformMonitoringPage {
  protected readonly monitoring = inject(PlatformMonitoringStore);
  private readonly transloco = inject(TranslocoService);

  protected readonly updatedAt = computed(() => {
    const generated = this.monitoring.data()?.generated_at;
    return generated ? TIME.format(new Date(generated)) : '';
  });

  protected readonly dianStatus = computed(() => {
    const status = this.monitoring.data()?.dian?.status ?? 'unknown';
    const known = status in DIAN_TONES ? status : 'unknown';
    return { label: this.text(`monitoring.dian.status.${known}`), tone: DIAN_TONES[known]! };
  });

  protected readonly dianStats = computed<MonitoringStat[]>(() => {
    const dian = this.monitoring.data()?.dian ?? {};
    const calls = Number(dian.calls ?? 0);
    const failures = Number(dian.communication_failures ?? 0);
    return [
      {
        label: this.text('monitoring.dian.calls'),
        value: NUMBER.format(calls),
        hint: this.text('monitoring.dian.failures', { count: NUMBER.format(failures) }),
      },
      {
        label: this.text('monitoring.dian.lastAnswer'),
        value: this.when(dian.last_answer_at, 'monitoring.dian.noAnswer'),
      },
      {
        label: this.text('monitoring.dian.lastFailure'),
        value: this.when(dian.last_failure_at, 'monitoring.dian.noFailure'),
      },
    ];
  });

  protected readonly queueStats = computed<MonitoringStat[]>(() => {
    const queue = this.monitoring.data()?.queue ?? {};
    const outbox = queue.outbox ?? {};
    const documents = queue.documents ?? {};
    const batches = queue.batches ?? {};
    const age = outbox.oldest_pending_age_seconds;
    return [
      {
        label: this.text('monitoring.queue.pending'),
        value: NUMBER.format(Number(outbox.pending ?? 0)),
        hint:
          age === null || age === undefined
            ? this.text('monitoring.queue.noPending')
            : this.text('monitoring.queue.oldest', { age: this.duration(Number(age)) }),
      },
      {
        label: this.text('monitoring.queue.processing'),
        value: NUMBER.format(Number(outbox.processing ?? 0)),
      },
      {
        label: this.text('monitoring.queue.failed'),
        value: NUMBER.format(Number(outbox.failed ?? 0)),
        hint: this.text('monitoring.queue.done', {
          count: NUMBER.format(Number(outbox.done ?? 0)),
        }),
      },
      {
        label: this.text('monitoring.queue.documents'),
        value: NUMBER.format(Number(documents.sent ?? 0) + Number(documents.unconfirmed ?? 0)),
        hint: this.text('monitoring.queue.documentsHint', {
          sent: NUMBER.format(Number(documents.sent ?? 0)),
          unconfirmed: NUMBER.format(Number(documents.unconfirmed ?? 0)),
        }),
      },
      {
        label: this.text('monitoring.queue.batches'),
        value: NUMBER.format(Number(batches.queued ?? 0) + Number(batches.sent ?? 0)),
        hint: this.text('monitoring.queue.batchesHint', {
          queued: NUMBER.format(Number(batches.queued ?? 0)),
          sent: NUMBER.format(Number(batches.sent ?? 0)),
        }),
      },
    ];
  });

  protected readonly errors = computed(() => this.monitoring.data()?.recent_errors ?? []);

  protected readonly columns = computed<UiTableColumn[]>(() => [
    { key: 'occurred_at', header: this.text('monitoring.errors.date'), nowrap: true },
    { key: 'company', header: this.text('monitoring.errors.company') },
    { key: 'type', header: this.text('monitoring.errors.type') },
    { key: 'message', header: this.text('monitoring.errors.message') },
  ]);

  // Sin `retry`: la tabla no ofrece botón; la página se actualiza sola.
  protected readonly tableLabels = computed<UiTableLabels>(() => ({
    loading: this.text('common.loading'),
    emptyTitle: this.text('monitoring.errors.empty'),
    errorTitle: this.text('monitoring.loadError'),
    retry: '',
    paginator: {
      navigation: this.text('common.paginator.navigation'),
      previous: this.text('common.paginator.previous'),
      next: this.text('common.paginator.next'),
      page: this.text('common.paginator.page'),
    },
  }));

  protected readonly trackById = (_: number, row: PlatformRecentError) => `${row.source}:${row.id}`;

  constructor() {
    this.monitoring.start();
  }

  protected dateOf(row: PlatformRecentError): string {
    return row.occurred_at ? DATE_TIME.format(new Date(row.occurred_at)) : '';
  }

  /** Lo que falló: el documento rechazado o fallido con su número, o la tarea del outbox. */
  protected typeOf(row: PlatformRecentError): string {
    if (row.source === 'document') {
      const key = row.type === 'rejected' ? 'rejected' : 'failed';
      return this.text(`monitoring.errors.document.${key}`, { number: row.document_number ?? '' });
    }
    const type = row.type ?? '';
    return OUTBOX_TYPES.includes(type) ? this.text(`monitoring.errors.outbox.${type}`) : type;
  }

  private when(value: string | null | undefined, emptyKey: string): string {
    return value ? TIME.format(new Date(value)) : this.text(emptyKey);
  }

  /** Una espera en horas y minutos, o «menos de un minuto». */
  private duration(seconds: number): string {
    const minutes = Math.floor(seconds / 60);
    if (minutes < 1) {
      return this.text('monitoring.age.lessThanMinute');
    }
    const hours = Math.floor(minutes / 60);
    const rest = minutes % 60;
    if (hours === 0) {
      return this.text('monitoring.age.minutes', { minutes: rest });
    }
    return this.text(rest === 0 ? 'monitoring.age.hours' : 'monitoring.age.hoursMinutes', {
      hours,
      minutes: rest,
    });
  }

  private text(key: string, params?: Record<string, unknown>): string {
    return platformText(this.transloco, key, params);
  }
}
