import { HttpContext } from '@angular/common/http';
import { inject } from '@angular/core';
import { ParamMap } from '@angular/router';
import {
  Api,
  ListPlatformAuditLogs$Params,
  PlatformAuditLogItem,
  listPlatformAuditLogs,
} from '@impifact/api';
import { SKIP_ERROR_TOAST, ServerListQuery, withServerList } from '@impifact/core';
import { signalStore } from '@ngrx/signals';
import { map } from 'rxjs';

/*
 * Visor de auditoría de la plataforma (`/plataforma/logs`): los registros de `listPlatformAuditLogs`, del más reciente
 * al más viejo, paginados por cursor en el servidor con `withServerList` de core. Los filtros viven en la URL (la única
 * fuente de verdad), así una búsqueda se comparte o se recarga; los nombres de sus parámetros van en español, como las
 * rutas del panel. El navegador nunca filtra ni ordena.
 */

/** Tipos de actor que acepta el Api, en el orden en que se ofrecen. */
export const AUDIT_ACTOR_TYPES = ['user', 'api_key', 'platform', 'system', 'anonymous'] as const;

/**
 * Acciones que escribe el rastro de auditoría del Api (`AuditActions`), con su etiqueta en español en
 * `auditLogs.actions`. Una acción que no está aquí se muestra con su nombre tal cual.
 */
export const AUDIT_ACTIONS = [
  'auth.login_succeeded',
  'auth.login_failed',
  'auth.logout',
  'auth.password_reset',
  'company.created',
  'company.updated',
  'company.software_updated',
  'company.certificate_uploaded',
  'company.mail_settings_updated',
  'company.logo_updated',
  'company.resolution_created',
  'company.resolution_updated',
  'company.production_switched',
  'company.environment_changed',
  'company.deactivated',
  'company.reactivated',
  'company.backup_requested',
  'company.backup_downloaded',
  'user.created',
  'user.role_changed',
  'user.deactivated',
  'user.reactivated',
  'api_key.created',
  'api_key.revoked',
  'plan.created',
  'plan.updated',
  'plan.assigned',
] as const;

/** Si la acción tiene etiqueta en español. */
export function isKnownAuditAction(action: string | null | undefined): boolean {
  return !!action && (AUDIT_ACTIONS as readonly string[]).includes(action);
}

export interface AuditLogFilters {
  /** NIT de la empresa, sin dígito de verificación. */
  companyNit?: string;
  /** Acción exacta, por ejemplo `company.updated`. */
  action?: string;
  /** Tipo de entidad exacto, por ejemplo `company`. */
  entityType?: string;
  /** Uno de `AUDIT_ACTOR_TYPES`. */
  actorType?: string;
  /** Primer día incluido (`YYYY-MM-DD`, calendario de Colombia). */
  from?: string;
  /** Último día incluido. */
  to?: string;
}

const PARAMS = {
  companyNit: 'empresa',
  action: 'accion',
  entityType: 'entidad',
  actorType: 'actor',
  from: 'desde',
  to: 'hasta',
} as const;

const PAGE_SIZE = 20;
const DATE = /^\d{4}-\d{2}-\d{2}$/;
const DIGITS = /^\d{1,20}$/;
/** Largo de `action` y `entity_type` en el Api. */
const MAX_TEXT = 100;

function text(value: string | null | undefined): string | undefined {
  const trimmed = value?.trim();
  return trimmed ? trimmed : undefined;
}

/** Lee los filtros de la URL; los valores que el Api no acepta se descartan, así un enlace viejo no da un error. */
export function auditLogFiltersFromParams(params: ParamMap): AuditLogFilters {
  const filters: AuditLogFilters = {};
  const companyNit = text(params.get(PARAMS.companyNit));
  const action = text(params.get(PARAMS.action));
  const entityType = text(params.get(PARAMS.entityType));
  const actorType = text(params.get(PARAMS.actorType));
  const from = text(params.get(PARAMS.from));
  const to = text(params.get(PARAMS.to));
  if (companyNit && DIGITS.test(companyNit)) filters.companyNit = companyNit;
  if (action && action.length <= MAX_TEXT) filters.action = action;
  if (entityType && entityType.length <= MAX_TEXT) filters.entityType = entityType;
  if (actorType && (AUDIT_ACTOR_TYPES as readonly string[]).includes(actorType)) {
    filters.actorType = actorType;
  }
  if (from && DATE.test(from)) filters.from = from;
  if (to && DATE.test(to)) filters.to = to;
  // Un rango al revés el Api lo rechaza: se queda solo el «desde».
  if (filters.from && filters.to && filters.from > filters.to) delete filters.to;
  return filters;
}

/** Parámetros de la URL para `router.navigate`; `null` borra el parámetro. */
export function auditLogFiltersToQueryParams(
  filters: AuditLogFilters,
): Record<string, string | null> {
  return {
    [PARAMS.companyNit]: text(filters.companyNit) ?? null,
    [PARAMS.action]: text(filters.action) ?? null,
    [PARAMS.entityType]: text(filters.entityType) ?? null,
    [PARAMS.actorType]: text(filters.actorType) ?? null,
    [PARAMS.from]: text(filters.from) ?? null,
    [PARAMS.to]: text(filters.to) ?? null,
  };
}

/** Traduce la consulta del store a los parámetros de `listPlatformAuditLogs`. */
export function auditLogParams(
  query: ServerListQuery<AuditLogFilters>,
): ListPlatformAuditLogs$Params {
  const { filters } = query;
  const params: ListPlatformAuditLogs$Params = { limit: query.pageSize };
  if (query.cursor) params.cursor = query.cursor;
  if (filters.companyNit) params.company_nit = filters.companyNit;
  if (filters.action) params.action = filters.action;
  if (filters.entityType) params.entity_type = filters.entityType;
  if (filters.actorType) params.actor_type = filters.actorType;
  if (filters.from) params.from = filters.from;
  if (filters.to) params.to = filters.to;
  return params;
}

/** Se provee en la página, así cada visita empieza limpia. La tabla muestra el error: sin aviso (toast) aparte. */
export const PlatformAuditLogsStore = signalStore(
  withServerList<PlatformAuditLogItem, AuditLogFilters>({
    filters: {},
    pageSize: PAGE_SIZE,
    loader: () => {
      const api = inject(Api);
      return (query) =>
        api
          .invoke(
            listPlatformAuditLogs,
            auditLogParams(query),
            new HttpContext().set(SKIP_ERROR_TOAST, true),
          )
          .pipe(
            map((page) => ({
              items: page.items ?? [],
              nextCursor: page.next_cursor ?? null,
            })),
          );
    },
  }),
);
