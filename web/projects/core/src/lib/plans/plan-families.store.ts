import { HttpClient, HttpContext } from '@angular/common/http';
import { effect, inject, untracked } from '@angular/core';
import { CanActivateFn, GuardResult, Router } from '@angular/router';
import { patchState, signalStore, withHooks, withMethods, withState } from '@ngrx/signals';
import { firstValueFrom } from 'rxjs';
import { ApiConfiguration } from '../api-shell';
import { SKIP_ERROR_TOAST } from '../http/api-request';
import { CORE_ROUTE_PATHS } from '../session/route-paths';
import { SessionStore } from '../session/session.store';

/**
 * Familias de los paquetes del plan (fase 7b, S2.1), con las claves del Api: `invoice` (facturas y notas), `payroll`,
 * `equivalent_document`, `support_document`, `events` (RADIAN) y `health_invoice` (factura del sector salud).
 */
export type PlanFamily =
  'invoice' | 'payroll' | 'equivalent_document' | 'support_document' | 'events' | 'health_invoice';

/** Lo que este store lee del resumen del tablero (`DashboardSummaryResponse.plan`). */
interface SummaryPlan {
  plan?: { families?: string[] | null } | null;
}

/** Ruta de `getDashboardSummary`; core no importa el barril del cliente generado (ver `api-shell.ts`). */
const SUMMARY_PATH = '/api/v1/dashboard/summary';

/** Alcance que pide el resumen del tablero. */
const SUMMARY_SCOPE = 'documents:read';

interface PlanFamiliesState {
  /** Familias del plan vigente; `null` si no se conocen (sin plan, sin empresa, cargando o con error). */
  families: readonly string[] | null;
  status: 'idle' | 'loading' | 'ready' | 'error';
}

/**
 * Familias que incluye el plan vigente de la empresa activa (NgRx SignalStore), del campo `plan.families` de
 * `GET /api/v1/dashboard/summary`. Se cargan solas al elegir empresa y se olvidan al cerrar la sesión. El panel las usa
 * para ocultar lo que el plan no incluye (menú, opción «Factura del sector salud», pantallas de documento soporte y
 * RADIAN), pero la autoridad es el Api, que responde 403 `plan.family_not_included`.
 *
 * Mientras no se sabe (sin plan contratado, que no tiene límites, sin el alcance, cargando o con error), `includes`
 * responde verdadero: el panel no esconde nada que el Api sí deje hacer.
 */
export const PlanFamiliesStore = signalStore(
  { providedIn: 'root' },
  withState<PlanFamiliesState>({ families: null, status: 'idle' }),
  withMethods(
    (
      store,
      http = inject(HttpClient),
      config = inject(ApiConfiguration),
      session = inject(SessionStore),
    ) => {
      let pending: Promise<void> = Promise.resolve();
      let loadedFor: string | null = null;
      // Cada carga tiene un número; la respuesta de otra empresa no pisa la de la empresa activa.
      let generation = 0;

      async function fetch(): Promise<void> {
        const mine = ++generation;
        patchState(store, { status: 'loading', families: null });
        try {
          const summary = await firstValueFrom(
            http.get<SummaryPlan>(`${config.rootUrl}${SUMMARY_PATH}`, {
              context: new HttpContext().set(SKIP_ERROR_TOAST, true),
            }),
          );
          if (mine === generation) {
            patchState(store, { families: summary.plan?.families ?? null, status: 'ready' });
          }
        } catch {
          if (mine === generation) {
            patchState(store, { families: null, status: 'error' });
          }
        }
      }

      /** La empresa activa si la sesión puede leer el resumen del tablero; `null` si no. */
      function readableCompany(): string | null {
        const companyId = session.isAuthenticated() ? session.companyId() : null;
        return companyId !== null && session.hasScope(SUMMARY_SCOPE) ? companyId : null;
      }

      return {
        /** Verdadero si el plan incluye la familia, o si no se sabe (ver la descripción del store). */
        includes(family: PlanFamily): boolean {
          const families = store.families();
          return families === null || families.includes(family);
        },
        /**
         * Carga las familias de la empresa activa si todavía no son las suyas y espera la carga en curso. Sin empresa o
         * sin el alcance, las olvida.
         */
        sync(): Promise<void> {
          const companyId = readableCompany();
          if (companyId === null) {
            loadedFor = null;
            generation++;
            pending = Promise.resolve();
            patchState(store, { families: null, status: 'idle' });
          } else if (companyId !== loadedFor) {
            loadedFor = companyId;
            pending = fetch();
          }
          return pending;
        },
      };
    },
  ),
  withHooks((store, session = inject(SessionStore)) => ({
    onInit() {
      effect(() => {
        // Se lee aquí para que el efecto siga la sesión; `sync` decide si hace falta pedirlas.
        void [session.isAuthenticated(), session.companyId(), session.scopes()];
        untracked(() => void store.sync());
      });
    },
  })),
);

/**
 * Exige que el plan vigente incluya la familia (fase 7b, S2.1); si no, manda al inicio. Va después de los guards de
 * sesión y alcance. Espera la carga de las familias; sin plan o si no se pudieron leer, deja pasar (el Api decide).
 */
export function planFamilyGuard(family: PlanFamily): CanActivateFn {
  return async (): Promise<GuardResult> => {
    const session = inject(SessionStore);
    const families = inject(PlanFamiliesStore);
    const router = inject(Router);
    const paths = inject(CORE_ROUTE_PATHS);
    await session.restore();
    await families.sync();
    return families.includes(family) ? true : router.parseUrl(paths.home);
  };
}
