/*
 * Roles de personal de una empresa y los alcances con que el Api decide qué puede hacer cada uno (fase 7b, S5.1).
 * Las pantallas los usan para ocultar lo que no corresponde; la autoridad es el Api, que valida rol, alcance y empresa
 * en cada endpoint.
 */

/** Emitir todo: facturas, notas, documento soporte, nota de ajuste y eventos RADIAN. */
export const DOCUMENTS_WRITE_SCOPE = 'documents:write';

/** Emitir solo facturas (todas sus variantes) y sus notas crédito y débito. `documents:write` lo incluye. */
export const INVOICES_WRITE_SCOPE = 'invoices:write';

/** Cualquiera de estos alcances emite facturas y sus notas. */
export const INVOICE_ISSUE_SCOPES: readonly string[] = [
  DOCUMENTS_WRITE_SCOPE,
  INVOICES_WRITE_SCOPE,
];

/**
 * Roles de personal, del que más puede al que menos: dueño, administrador (configura y maneja usuarios, sin
 * administrar dueños), vendedor, auxiliar de facturación (facturas y notas) y contador (solo consulta).
 */
export const STAFF_ROLES = ['owner', 'admin', 'seller', 'billing_assistant', 'accountant'] as const;

export type StaffRole = (typeof STAFF_ROLES)[number];

/** Roles que configuran la empresa, manejan sus usuarios y sus llaves de API. */
export const COMPANY_MANAGER_ROLES: readonly string[] = ['owner', 'admin'];

/** Roles que consultan los documentos de la empresa: todo el personal. */
export const DOCUMENT_READER_ROLES: readonly string[] = [...STAFF_ROLES];

/** Roles que emiten y por eso usan clientes y productos: todo el personal menos el contador. */
export const ISSUER_ROLES: readonly string[] = ['owner', 'admin', 'seller', 'billing_assistant'];

/** Roles que consultan el plan de la empresa: el dueño, el administrador y el contador. */
export const PLAN_READER_ROLES: readonly string[] = ['owner', 'admin', 'accountant'];

/** Lo que se necesita de la sesión para decidir por alcance. */
export interface ScopeHolder {
  hasScope(scope: string): boolean;
}

/** Si la sesión tiene alguno de los alcances. */
export function hasAnyScope(session: ScopeHolder, scopes: readonly string[]): boolean {
  return scopes.some((scope) => session.hasScope(scope));
}

/** Si la sesión emite facturas y sus notas (`documents:write` o `invoices:write`). */
export function canIssueInvoices(session: ScopeHolder): boolean {
  return hasAnyScope(session, INVOICE_ISSUE_SCOPES);
}
