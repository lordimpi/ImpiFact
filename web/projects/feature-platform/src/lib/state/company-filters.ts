import { HttpParams } from '@angular/common/http';
import { ParamMap } from '@angular/router';

/*
 * Filtros de la lista de empresas de la plataforma. Viven en la URL (`?q=` la búsqueda y `?alerta=` la alerta), así un
 * enlace compartido abre la lista igual y el botón «Atrás» vuelve al filtro anterior.
 */

/** Alertas de una empresa que calcula el Api, en el orden fijo en que las devuelve (y en que se muestran). */
export const COMPANY_ALERTS = [
  'certificate_expired',
  'certificate_expiring',
  'no_certificate',
  'incomplete_setup',
  'resolution_alert',
] as const;

export type CompanyAlert = (typeof COMPANY_ALERTS)[number];

export interface CompanyFilters {
  /** Texto buscado, sin espacios a los lados. */
  term: string;
  /** Alerta aplicada; `null` son todas las empresas. */
  alert: CompanyAlert | null;
}

/** Parámetros de la URL de la lista. */
export const SEARCH_PARAM = 'q';
export const ALERT_PARAM = 'alerta';

export function isCompanyAlert(value: string | null | undefined): value is CompanyAlert {
  return (COMPANY_ALERTS as readonly string[]).includes(value ?? '');
}

/** Lee los filtros de la URL; una alerta desconocida se ignora (se muestran todas). */
export function companyFiltersFromParams(params: ParamMap): CompanyFilters {
  const alert = params.get(ALERT_PARAM);
  return {
    term: (params.get(SEARCH_PARAM) ?? '').trim(),
    alert: isCompanyAlert(alert) ? alert : null,
  };
}

export function sameCompanyFilters(a: CompanyFilters, b: CompanyFilters): boolean {
  return a.term === b.term && a.alert === b.alert;
}

/** Parámetros del Api para exportar (`exportPlatformCompaniesCsv`, `exportPlatformCompaniesXlsx`): sin paginación. */
export function companyExportParams({ term, alert }: CompanyFilters): HttpParams {
  let params = new HttpParams();
  if (term) params = params.set('search', term);
  if (alert) params = params.set('alert', alert);
  return params;
}
