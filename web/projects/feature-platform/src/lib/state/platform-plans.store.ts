import { HttpContext } from '@angular/common/http';
import { inject } from '@angular/core';
import {
  Api,
  CreatePlanCommand,
  PlanResponse,
  StorePlanCommand,
  createPlan,
  listPlans,
  savePlan,
} from '@impifact/api';
import { SKIP_ERROR_TOAST } from '@impifact/core';
import { patchState, signalStore, withMethods, withProps, withState } from '@ngrx/signals';
import { firstValueFrom } from 'rxjs';

/** Plan de la plataforma con los números ya convertidos (el Api los puede mandar como número o como texto). */
export interface PlatformPlan {
  id: number;
  name: string;
  period: number;
  qtyInvoice: number | null;
  qtyPayroll: number | null;
  qtyRadian: number | null;
  qtyDs: number | null;
  /** Facturas del sector salud; `null` si el plan no incluye ese paquete. */
  qtyHealth: number | null;
  /** Familias que incluye el plan (fase 7b, S2.1), con las claves del Api. */
  families: string[];
  active: boolean;
  observations: string | null;
}

/** Las cuatro familias del contrato del PHP: las de un plan que el Api devuelve sin `families`. */
export const PHP_FAMILIES: readonly string[] = ['invoice', 'payroll', 'support_document', 'events'];

const toNumber = (value: number | string | null | undefined): number | null => {
  if (value === null || value === undefined || value === '') {
    return null;
  }
  const parsed = Number(value);
  return Number.isFinite(parsed) ? parsed : null;
};

export function toPlatformPlan(plan: PlanResponse): PlatformPlan {
  return {
    id: toNumber(plan.id) ?? 0,
    name: plan.name ?? '',
    period: toNumber(plan.period) ?? 0,
    qtyInvoice: toNumber(plan.qty_docs_invoice),
    qtyPayroll: toNumber(plan.qty_docs_payroll),
    qtyRadian: toNumber(plan.qty_docs_radian),
    qtyDs: toNumber(plan.qty_docs_ds),
    qtyHealth: toNumber(plan.qty_docs_health),
    families: plan.families ? [...plan.families] : [...PHP_FAMILIES],
    active: plan.state !== false,
    observations: plan.observations ?? null,
  };
}

interface PlatformPlansState {
  plans: PlatformPlan[];
  loading: boolean;
  error: unknown;
  loaded: boolean;
}

/**
 * Planes de la plataforma (NgRx SignalStore del feature), compartidos por la lista de planes y la asignación a una
 * empresa. El Api devuelve todos los planes en una sola respuesta, sin paginar (son pocos); `data` es una lista.
 */
export const PlatformPlansStore = signalStore(
  { providedIn: 'root' },
  withState<PlatformPlansState>({ plans: [], loading: false, error: null, loaded: false }),
  withProps(() => ({ _api: inject(Api) })),
  withMethods((store) => ({
    async load(): Promise<void> {
      patchState(store, { loading: true, error: null });
      try {
        const response = await firstValueFrom(store._api.invoke(listPlans));
        const data: unknown = response.data;
        const plans = Array.isArray(data) ? (data as PlanResponse[]).map(toPlatformPlan) : [];
        patchState(store, {
          plans: plans.sort((a, b) => a.id - b.id),
          loading: false,
          loaded: true,
        });
      } catch (error) {
        patchState(store, { loading: false, error });
      }
    },
    /**
     * Crea un plan (`POST /plans`); el Api le asigna el id. Lanza el error sin aviso automático: el formulario lo
     * muestra junto a su campo.
     */
    async create(body: CreatePlanCommand): Promise<void> {
      await firstValueFrom(
        store._api.invoke(createPlan, { body }, new HttpContext().set(SKIP_ERROR_TOAST, true)),
      );
    },
    /** Cambia un plan que ya existe (`PUT /plans/{id}`). Lanza el error sin aviso automático, como `create`. */
    async save(id: number, body: StorePlanCommand): Promise<void> {
      await firstValueFrom(
        store._api.invoke(savePlan, { id, body }, new HttpContext().set(SKIP_ERROR_TOAST, true)),
      );
    },
  })),
);
