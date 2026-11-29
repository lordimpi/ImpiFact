import { WritableSignal } from '@angular/core';
import {
  FieldTree,
  ValidationError,
  form,
  hidden,
  maxLength,
  pattern,
  readonly,
  required,
} from '@angular/forms/signals';
import { AppError } from '@impifact/core';
import { CreatePlanCommand, StorePlanCommand } from '@impifact/api';
import { PlatformPlan } from '../state/platform-plans.store';

/*
 * Formularios del feature con Signal Forms. Solo validan forma (obligatorio, largo y números enteros); las reglas
 * (nombre único, plan o empresa que existen) las aplica el Api y sus errores por campo llegan con su texto.
 */

const WHOLE_NUMBER = /^\d+$/;

/** Periodos que acepta el Api: 1 mensual, 2 anual, 3 paquete. */
export const PLAN_PERIODS: readonly number[] = [1, 2, 3];

export interface PlanModel {
  id: string;
  name: string;
  period: string;
  qty_docs_invoice: string;
  qty_docs_payroll: string;
  qty_docs_radian: string;
  qty_docs_ds: string;
  qty_docs_health: string;
  include_invoice: boolean;
  include_payroll: boolean;
  include_events: boolean;
  include_support_document: boolean;
  include_health_invoice: boolean;
  state: boolean;
  observations: string;
}

export const PLAN_FIELDS: readonly (keyof PlanModel & string)[] = [
  'id',
  'name',
  'period',
  'qty_docs_invoice',
  'qty_docs_payroll',
  'qty_docs_radian',
  'qty_docs_ds',
  'qty_docs_health',
  'observations',
];

export const QUANTITY_FIELDS = [
  'qty_docs_invoice',
  'qty_docs_payroll',
  'qty_docs_radian',
  'qty_docs_ds',
  'qty_docs_health',
] as const;

/**
 * Paquetes que se venden en un plan (fase 7b, S2.1): la familia del Api, la casilla que la incluye, su campo de
 * cantidad y la clave de sus textos. Un plan incluye una familia si está marcada; las demás no se pueden emitir.
 */
export const PLAN_PACKAGES = [
  { family: 'invoice', include: 'include_invoice', quantity: 'qty_docs_invoice', text: 'invoice' },
  { family: 'payroll', include: 'include_payroll', quantity: 'qty_docs_payroll', text: 'payroll' },
  { family: 'events', include: 'include_events', quantity: 'qty_docs_radian', text: 'radian' },
  {
    family: 'support_document',
    include: 'include_support_document',
    quantity: 'qty_docs_ds',
    text: 'ds',
  },
  {
    family: 'health_invoice',
    include: 'include_health_invoice',
    quantity: 'qty_docs_health',
    text: 'health',
  },
] as const;

export type PlanPackage = (typeof PLAN_PACKAGES)[number];

/** Verdadero si el modelo no incluye ninguna familia: el Api lo rechaza. */
export function withoutFamilies(model: PlanModel): boolean {
  return PLAN_PACKAGES.every((item) => !model[item.include]);
}

/** Plan nuevo: sin id, que lo asigna el Api al crearlo (`createPlan`). */
export function emptyPlan(): PlanModel {
  return {
    id: '',
    name: '',
    period: '1',
    qty_docs_invoice: '',
    qty_docs_payroll: '',
    qty_docs_radian: '',
    qty_docs_ds: '',
    qty_docs_health: '',
    // Un plan nuevo tiene las cuatro familias de siempre; la factura del sector salud es un paquete aparte.
    include_invoice: true,
    include_payroll: true,
    include_events: true,
    include_support_document: true,
    include_health_invoice: false,
    state: true,
    observations: '',
  };
}

const text = (value: number | null) => (value === null ? '' : String(value));

export function planModel(plan: PlatformPlan): PlanModel {
  return {
    id: String(plan.id),
    name: plan.name,
    period: String(plan.period),
    qty_docs_invoice: text(plan.qtyInvoice),
    qty_docs_payroll: text(plan.qtyPayroll),
    qty_docs_radian: text(plan.qtyRadian),
    qty_docs_ds: text(plan.qtyDs),
    qty_docs_health: text(plan.qtyHealth),
    include_invoice: plan.families.includes('invoice'),
    include_payroll: plan.families.includes('payroll'),
    include_events: plan.families.includes('events'),
    include_support_document: plan.families.includes('support_document'),
    include_health_invoice: plan.families.includes('health_invoice'),
    state: plan.active,
    observations: plan.observations ?? '',
  };
}

/**
 * `editing` dice si el plan ya existe: entonces su id se muestra sin poder cambiarlo (es la dirección del `PUT`). Al
 * crear, el id no existe todavía: lo asigna el Api.
 */
export function createPlanForm(
  model: WritableSignal<PlanModel>,
  editing: () => boolean,
): FieldTree<PlanModel> {
  return form(model, (path) => {
    hidden(path.id, { when: () => !editing() });
    readonly(path.id);
    required(path.id);
    pattern(path.id, WHOLE_NUMBER);
    required(path.name);
    maxLength(path.name, 100);
    required(path.period);
    for (const name of QUANTITY_FIELDS) {
      pattern(path[name], WHOLE_NUMBER);
    }
    maxLength(path.observations, 500);
  });
}

const optionalNumber = (value: string) => (value.trim() === '' ? null : Number(value));

/** Cuerpo de `savePlan` (`PUT /plans/{id}`), para cambiar un plan que ya existe. */
export function planCommand(model: PlanModel): StorePlanCommand {
  return { id: Number(model.id), ...newPlanCommand(model) };
}

/**
 * Cuerpo de `createPlan` (`POST /plans`): sin id, que lo asigna el Api. Lleva siempre `families`, las familias marcadas.
 * Una familia de `qty_docs_*` que no está marcada va con 0 (el Api pide los cuatro campos del PHP); la cantidad de salud
 * solo va si el paquete está marcado.
 */
export function newPlanCommand(model: PlanModel): CreatePlanCommand {
  const included = (item: PlanPackage) => model[item.include];
  const quantity = (item: PlanPackage) =>
    included(item) ? optionalNumber(model[item.quantity]) : 0;
  const [invoice, payroll, events, supportDocument, health] = PLAN_PACKAGES;
  return {
    name: model.name.trim(),
    period: Number(model.period),
    families: PLAN_PACKAGES.filter(included).map((item) => item.family),
    qty_docs_invoice: quantity(invoice),
    qty_docs_payroll: quantity(payroll),
    qty_docs_radian: quantity(events),
    qty_docs_ds: quantity(supportDocument),
    ...(included(health) ? { qty_docs_health: optionalNumber(model.qty_docs_health) } : {}),
    state: model.state,
    observations: model.observations.trim() === '' ? null : model.observations.trim(),
  };
}

export interface AssignModel {
  nit: string;
  plan_id: string;
}

export function createAssignForm(model: WritableSignal<AssignModel>): FieldTree<AssignModel> {
  return form(model, (path) => {
    required(path.nit);
    pattern(path.nit, WHOLE_NUMBER);
    required(path.plan_id);
  });
}

export const emptyAssign = (): AssignModel => ({ nit: '', plan_id: '' });

type Translate = (key: string, params?: Record<string, unknown>) => string;

/**
 * Mensaje bajo un campo: el primer error, solo después de tocarlo o de intentar enviar. Un error del Api va primero
 * (explica mejor que el del cliente). `formatKey` reemplaza el texto del error de formato cuando el campo tiene uno
 * propio (por defecto, el de número entero).
 */
export function fieldMessage(
  state: { touched(): boolean; errors(): readonly ValidationError[] },
  translate: Translate,
  formatKey = 'common.wholeNumber',
): string | null {
  const errors = state.touched() ? state.errors() : [];
  const error = errors.find((item) => item.kind === 'server') ?? errors[0];
  if (!error) {
    return null;
  }
  switch (error.kind) {
    case 'required':
      return translate('common.required');
    case 'email':
      return translate('common.email');
    case 'pattern':
      return translate(formatKey);
    case 'maxLength':
      return translate('common.maxLength', { max: (error as { maxLength?: number }).maxLength });
    default:
      return error.message ?? null;
  }
}

/** Errores por campo del Api que se ponen junto a su campo (los nombres del modelo son los del JSON del Api). */
export function serverFieldErrors<Model extends object>(
  tree: FieldTree<Model>,
  names: readonly (keyof Model & string)[],
  error: AppError,
) {
  const fields = tree as unknown as Record<string, FieldTree<unknown>>;
  return names.flatMap((name) => {
    const message = error.fieldErrors[name]?.[0];
    const fieldTree = fields[name];
    return message && fieldTree ? [{ kind: 'server', message, fieldTree }] : [];
  });
}
