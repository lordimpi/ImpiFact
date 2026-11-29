import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router } from '@angular/router';
import { PlatformAuditLogItem } from '@impifact/api';
import {
  ButtonComponent,
  CardComponent,
  DatePickerComponent,
  DialogComponent,
  DigitsOnlyDirective,
  FieldComponent,
  InputDirective,
  PageTitleComponent,
  SelectComponent,
  TableCellDirective,
  TableComponent,
  UiTableColumn,
  UiTableLabels,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { map } from 'rxjs';
import { platformText, providePlatformI18n } from '../platform-i18n';
import {
  AUDIT_ACTOR_TYPES,
  AuditLogFilters,
  PlatformAuditLogsStore,
  auditLogFiltersFromParams,
  auditLogFiltersToQueryParams,
  isKnownAuditAction,
} from '../state/platform-audit-logs.store';

/** Fecha y hora de cada registro, en la hora de Colombia. */
const DATE_TIME = new Intl.DateTimeFormat('es-CO', {
  dateStyle: 'medium',
  timeStyle: 'medium',
  timeZone: 'America/Bogota',
});

/**
 * Página `/plataforma/logs`: el visor de auditoría de la plataforma (`listPlatformAuditLogs`), del registro más reciente
 * al más viejo, con paginación por cursor en el servidor. Los filtros (empresa por NIT, acción, tipo de entidad, tipo
 * de actor y rango de fechas del calendario de Colombia) viven en la URL: se pueden compartir y sobreviven a una
 * recarga. Cada acción conocida se muestra con su etiqueta en español y, debajo, su nombre (el que se usa en el filtro);
 * una acción desconocida, solo con su nombre. «Ver» abre un diálogo con todos los datos del registro y sus cambios; el Api ya enmascara los secretos
 * (`***`). No hay botón para recargar: cada filtro aplicado es una consulta nueva.
 */
@Component({
  selector: 'feat-platform-audit-logs-page',
  imports: [
    TranslocoPipe,
    ButtonComponent,
    CardComponent,
    DatePickerComponent,
    DialogComponent,
    DigitsOnlyDirective,
    FieldComponent,
    InputDirective,
    PageTitleComponent,
    SelectComponent,
    TableComponent,
    TableCellDirective,
  ],
  providers: [providePlatformI18n(), PlatformAuditLogsStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './platform-audit-logs.page.html',
  styleUrls: ['./platform-page.css', './platform-audit-logs.page.css'],
})
export class PlatformAuditLogsPage {
  protected readonly store = inject(PlatformAuditLogsStore);
  private readonly router = inject(Router);
  private readonly route = inject(ActivatedRoute);
  private readonly transloco = inject(TranslocoService);

  /** Filtros de la URL: la única fuente de verdad de la consulta. */
  protected readonly filters = toSignal(
    this.route.queryParamMap.pipe(map((params) => auditLogFiltersFromParams(params))),
    { initialValue: {} as AuditLogFilters },
  );

  // Lo escrito en el formulario; se lleva a la URL al aplicar.
  protected readonly companyNit = signal('');
  protected readonly action = signal('');
  protected readonly entityType = signal('');
  protected readonly actorType = signal('');
  protected readonly from = signal('');
  protected readonly to = signal('');

  /** Registro abierto en el diálogo de detalle. */
  protected readonly selected = signal<PlatformAuditLogItem | null>(null);
  protected readonly detailOpen = signal(false);

  /** Tipos de actor para la lista; '' (todos) primero. */
  protected readonly actorOptions = computed(() => [
    { id: '', name: this.text('auditLogs.filters.anyActor') },
    ...AUDIT_ACTOR_TYPES.map((type) => ({ id: type, name: this.text(`auditLogs.actors.${type}`) })),
  ]);

  protected readonly columns = computed<UiTableColumn[]>(() => [
    { key: 'created_at', header: this.text('auditLogs.columns.date') },
    { key: 'company', header: this.text('auditLogs.columns.company') },
    { key: 'actor', header: this.text('auditLogs.columns.actor') },
    { key: 'action', header: this.text('auditLogs.columns.action') },
    { key: 'entity', header: this.text('auditLogs.columns.entity') },
    { key: 'detail', header: this.text('auditLogs.columns.detail') },
  ]);

  protected readonly labels = computed<UiTableLabels>(() => ({
    loading: this.text('auditLogs.loading'),
    emptyTitle: this.text(this.filtered() ? 'auditLogs.noMatch' : 'auditLogs.emptyTitle'),
    emptyDescription: this.text(
      this.filtered() ? 'auditLogs.noMatchDescription' : 'auditLogs.emptyDescription',
    ),
    errorTitle: this.text('auditLogs.errorTitle'),
    errorDescription: this.text('auditLogs.errorDescription'),
    retry: this.text('common.retry'),
    paginator: {
      navigation: this.text('common.paginator.navigation'),
      previous: this.text('common.paginator.previous'),
      next: this.text('common.paginator.next'),
      page: this.text('common.paginator.page'),
    },
  }));

  protected readonly detailTitle = computed(() =>
    this.text('auditLogs.detail.title', { id: this.selected()?.id ?? '' }),
  );

  /** Los cambios del registro abierto, con sangría para leerlos; nulo si no tiene. */
  protected readonly detailChanges = computed(() => {
    const changes = this.selected()?.changes;
    return changes ? JSON.stringify(changes, null, 2) : null;
  });

  protected readonly trackById = (_: number, row: PlatformAuditLogItem) => row.id;

  private readonly filtered = computed(() => Object.keys(this.filters()).length > 0);

  constructor() {
    // Cada cambio de la URL (filtros aplicados, atrás, enlace compartido) es una consulta nueva desde la página 1.
    this.route.queryParamMap
      .pipe(
        map((params) => auditLogFiltersFromParams(params)),
        takeUntilDestroyed(),
      )
      .subscribe((filters) => this.store.setFilters(filters));

    // El formulario muestra lo que se está consultando, también al volver atrás o abrir un enlace.
    effect(() => {
      const filters = this.filters();
      this.companyNit.set(filters.companyNit ?? '');
      this.action.set(filters.action ?? '');
      this.entityType.set(filters.entityType ?? '');
      this.actorType.set(filters.actorType ?? '');
      this.from.set(filters.from ?? '');
      this.to.set(filters.to ?? '');
    });
  }

  protected read(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  /** Lleva los filtros a la URL; el cambio de la URL dispara la consulta. */
  protected apply(event: Event): void {
    event.preventDefault();
    this.navigate({
      companyNit: this.companyNit(),
      action: this.action(),
      entityType: this.entityType(),
      actorType: this.actorType(),
      from: this.from(),
      to: this.to(),
    });
  }

  protected clear(): void {
    this.navigate({});
  }

  protected openDetail(row: PlatformAuditLogItem): void {
    this.selected.set(row);
    this.detailOpen.set(true);
  }

  protected date(value: string | undefined): string {
    return value ? DATE_TIME.format(new Date(value)) : '';
  }

  protected actorLabel(type: string | undefined): string {
    return type && (AUDIT_ACTOR_TYPES as readonly string[]).includes(type)
      ? this.text(`auditLogs.actors.${type}`)
      : (type ?? '');
  }

  /** La etiqueta en español de la acción; su nombre tal cual si no la tiene. */
  protected actionLabel(action: string | undefined): string {
    return isKnownAuditAction(action) ? this.text(`auditLogs.actions.${action}`) : (action ?? '');
  }

  protected isKnownAction(action: string | undefined): boolean {
    return isKnownAuditAction(action);
  }

  protected rowText(key: string, row: PlatformAuditLogItem): string {
    return this.text(key, {
      action: this.actionLabel(row.action),
      date: this.date(row.created_at),
    });
  }

  private navigate(filters: AuditLogFilters): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: auditLogFiltersToQueryParams(filters),
      queryParamsHandling: 'merge',
    });
  }

  private text(key: string, params?: Record<string, unknown>): string {
    return platformText(this.transloco, key, params);
  }
}
