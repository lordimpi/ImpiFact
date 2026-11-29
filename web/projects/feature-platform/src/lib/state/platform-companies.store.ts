import { HttpContext } from '@angular/common/http';
import { inject } from '@angular/core';
import {
  Api,
  PlatformCompanyAlertCountsResponse,
  PlatformCompanyItem,
  countPlatformCompanyAlerts,
  listPlatformCompanies,
} from '@impifact/api';
import { SKIP_ERROR_TOAST } from '@impifact/core';
import { patchState, signalStore, withMethods, withState } from '@ngrx/signals';
import { rxMethod } from '@ngrx/signals/rxjs-interop';
import { EMPTY, catchError, pipe, switchMap, tap } from 'rxjs';
import { CompanyAlert, CompanyFilters } from './company-filters';

/** Pausa tras la última tecla antes de buscar en el servidor. */
export const COMPANY_SEARCH_DEBOUNCE_MS = 300;

const PAGE_SIZE = 20;

interface PlatformCompaniesState {
  items: PlatformCompanyItem[];
  /** Texto buscado (sin espacios a los lados). */
  term: string;
  /** Alerta por la que se filtra la lista; `null` son todas las empresas. */
  alert: CompanyAlert | null;
  nextCursor: string | null;
  status: 'loading' | 'ready' | 'error';
  /** Se está trayendo la página siguiente («Cargar más»). */
  loadingMore: boolean;
  /** Empresas por alerta de la búsqueda actual (`countPlatformCompanyAlerts`); `null` mientras no se conocen. */
  counts: PlatformCompanyAlertCountsResponse | null;
  /** Búsqueda de la que son los conteos; `null` antes de pedirlos o si fallaron. */
  countsTerm: string | null;
}

interface PageRequest extends CompanyFilters {
  cursor: string | null;
}

/**
 * Empresas de la plataforma (NgRx SignalStore) para el administrador: el Api busca por nombre o NIT (`search`), filtra
 * por una alerta (`alert`) y pagina por cursor (`listPlatformCompanies`); «Cargar más» suma la página siguiente a la
 * lista. Los conteos por alerta (`countPlatformCompanyAlerts`) siguen solo a la búsqueda: cambiar el filtro de alerta no
 * los vuelve a pedir. El navegador nunca descarga la lista completa ni filtra. Se provee en la página, que le pasa los
 * filtros de la URL.
 */
export const PlatformCompaniesStore = signalStore(
  withState<PlatformCompaniesState>({
    items: [],
    term: '',
    alert: null,
    nextCursor: null,
    status: 'loading',
    loadingMore: false,
    counts: null,
    countsTerm: null,
  }),
  withMethods((store, api = inject(Api)) => {
    const quiet = () => new HttpContext().set(SKIP_ERROR_TOAST, true);

    // switchMap: una consulta nueva cancela la anterior, así una respuesta vieja nunca pisa la vigente.
    const fetch = rxMethod<PageRequest>(
      pipe(
        tap(({ term, alert, cursor }) =>
          patchState(
            store,
            cursor
              ? { loadingMore: true }
              : { term, alert, items: [], nextCursor: null, status: 'loading' },
          ),
        ),
        switchMap(({ term, alert, cursor }) =>
          api
            .invoke(
              listPlatformCompanies,
              {
                ...(term ? { search: term } : {}),
                ...(alert ? { alert } : {}),
                ...(cursor ? { cursor } : {}),
                limit: PAGE_SIZE,
              },
              quiet(),
            )
            .pipe(
              tap((page) =>
                patchState(store, {
                  items: cursor ? [...store.items(), ...(page.items ?? [])] : (page.items ?? []),
                  nextCursor: page.next_cursor ?? null,
                  status: 'ready',
                  loadingMore: false,
                }),
              ),
              catchError(() => {
                patchState(store, { status: 'error', loadingMore: false });
                return EMPTY;
              }),
            ),
        ),
      ),
    );

    const count = rxMethod<string>(
      pipe(
        tap((term) => patchState(store, { counts: null, countsTerm: term })),
        switchMap((term) =>
          api.invoke(countPlatformCompanyAlerts, term ? { search: term } : {}, quiet()).pipe(
            tap((counts) => patchState(store, { counts })),
            catchError(() => {
              // Sin conteos las tarjetas filtran igual; se vuelven a pedir con la próxima búsqueda o al reintentar.
              patchState(store, { countsTerm: null });
              return EMPTY;
            }),
          ),
        ),
      ),
    );

    return {
      /** Aplica los filtros de la URL: pide la primera página y, si cambió la búsqueda, los conteos. */
      setFilters({ term, alert }: CompanyFilters): void {
        fetch({ term, alert, cursor: null });
        if (store.countsTerm() !== term) {
          count(term);
        }
      },
      loadMore(): void {
        const cursor = store.nextCursor();
        if (cursor && !store.loadingMore()) {
          fetch({ term: store.term(), alert: store.alert(), cursor });
        }
      },
      /** Vuelve a pedir la primera página de los filtros actuales (y los conteos, si no llegaron). */
      retry(): void {
        fetch({ term: store.term(), alert: store.alert(), cursor: null });
        if (store.countsTerm() !== store.term()) {
          count(store.term());
        }
      },
      /** Muestra en la fila el plan recién asignado, sin volver a pedir la lista. */
      setPlan(companyId: string, planId: number, planName: string): void {
        patchState(store, {
          items: store
            .items()
            .map((company) =>
              company.id === companyId
                ? { ...company, plan_id: planId, plan_name: planName }
                : company,
            ),
        });
      },
      /** Muestra en la fila el estado que devolvió el Api al desactivar o reactivar la empresa. */
      setActive(companyId: string, isActive: boolean): void {
        patchState(store, {
          items: store
            .items()
            .map((company) =>
              company.id === companyId ? { ...company, is_active: isActive } : company,
            ),
        });
      },
    };
  }),
);
