import { convertToParamMap } from '@angular/router';
import { ServerListQuery } from '@impifact/core';
import {
  AuditLogFilters,
  auditLogFiltersFromParams,
  auditLogFiltersToQueryParams,
  auditLogParams,
} from './platform-audit-logs.store';

const query = (
  filters: AuditLogFilters,
  cursor: string | null = null,
): ServerListQuery<AuditLogFilters> => ({ cursor, page: 1, pageSize: 20, sort: null, filters });

describe('platform audit log filters', () => {
  it('reads every filter from its Spanish URL parameter', () => {
    const filters = auditLogFiltersFromParams(
      convertToParamMap({
        empresa: ' 900123456 ',
        accion: 'company.updated',
        entidad: 'Company',
        actor: 'api_key',
        desde: '2026-01-10',
        hasta: '2026-01-12',
      }),
    );

    expect(filters).toEqual({
      companyNit: '900123456',
      action: 'company.updated',
      entityType: 'Company',
      actorType: 'api_key',
      from: '2026-01-10',
      to: '2026-01-12',
    });
  });

  it('drops the values the API would reject, so an old link never ends in an error', () => {
    const filters = auditLogFiltersFromParams(
      convertToParamMap({
        empresa: '900-123',
        accion: 'a'.repeat(101),
        entidad: '   ',
        actor: 'robot',
        desde: '10/01/2026',
        hasta: '2026-1-2',
      }),
    );

    expect(filters).toEqual({});
  });

  it('keeps only «desde» when the range is reversed', () => {
    expect(
      auditLogFiltersFromParams(convertToParamMap({ desde: '2026-01-12', hasta: '2026-01-10' })),
    ).toEqual({ from: '2026-01-12' });
  });

  it('writes the filters to the URL and clears the empty ones', () => {
    expect(
      auditLogFiltersToQueryParams({ companyNit: '900123456', action: ' ', actorType: 'user' }),
    ).toEqual({
      empresa: '900123456',
      accion: null,
      entidad: null,
      actor: 'user',
      desde: null,
      hasta: null,
    });
  });

  it('turns the filters, the page size and the cursor into the API parameters', () => {
    expect(
      auditLogParams(
        query(
          {
            companyNit: '900123456',
            action: 'company.updated',
            entityType: 'Company',
            actorType: 'system',
            from: '2026-01-10',
            to: '2026-01-12',
          },
          'next-1',
        ),
      ),
    ).toEqual({
      limit: 20,
      cursor: 'next-1',
      company_nit: '900123456',
      action: 'company.updated',
      entity_type: 'Company',
      actor_type: 'system',
      from: '2026-01-10',
      to: '2026-01-12',
    });
    expect(auditLogParams(query({}))).toEqual({ limit: 20 });
  });
});
