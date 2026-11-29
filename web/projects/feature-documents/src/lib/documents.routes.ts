import { Routes } from '@angular/router';
import {
  DOCUMENT_READER_ROLES,
  INVOICE_ISSUE_SCOPES,
  companyGuard,
  planFamilyGuard,
  roleGuard,
  scopeGuard,
  unsavedChangesGuard,
} from '@impifact/core';
import { documentsTextsResolver } from './documents-i18n';

/*
 * Rutas del feature (sección 7 de la arquitectura del frontend): `/documentos`, `/documentos/nuevo`,
 * `/documentos/documento-soporte`, `/documentos/nota-credito`, `/documentos/nota-debito`, `/documentos/nota-ajuste`,
 * `/documentos/recibidos`, `/documentos/recibidos/:id` (facturas recibidas y sus eventos RADIAN) y `/documentos/:id`,
 * para todo el personal de una empresa activa (dueño, administrador, vendedor, auxiliar de facturación y contador;
 * fase 7b). Emitir pide además un alcance: la factura y sus notas crédito y débito, `documents:write` o
 * `invoices:write` (el auxiliar); el documento soporte y su nota de ajuste, `documents:write` (en las recibidas, cargar
 * una y registrar eventos también: sin él las páginas solo muestran). Las notas son rutas propias
 * (y no `nuevo?tipo=`) porque su formulario es otro (documento de referencia y concepto, sin pago) y así cada una
 * tiene su enlace; las tres usan la misma página con el tipo en `data`. El documento soporte y las recibidas (RADIAN) son
 * paquetes del plan (fase 7b, S2.1): si el plan vigente no los incluye, sus pantallas mandan al inicio. Este archivo entra en el bundle inicial y es mínimo: las páginas se cargan con
 * `import('./feature-documents')`, un solo chunk perezoso llamado `feature-documents` con su presupuesto en
 * `angular.json`.
 */
const loadFeature = () => import('./feature-documents');

/** Alcance que da el Api a quien emite todo (dueño, administrador y vendedor): documento soporte, notas de ajuste y RADIAN. */
export const ISSUE_SCOPE = 'documents:write';

/** Ruta de cada nota y los alcances que la emiten: la de ajuste es del documento soporte. */
const NOTE_SCOPES: Record<'credit' | 'debit' | 'adjustment', readonly string[]> = {
  credit: INVOICE_ISSUE_SCOPES,
  debit: INVOICE_ISSUE_SCOPES,
  adjustment: [ISSUE_SCOPE],
};

/** Ruta de cada nota; la de ajuste corrige un documento soporte (`?soporte=<id>`). */
const NOTE_PATHS = {
  credit: 'nota-credito',
  debit: 'nota-debito',
  adjustment: 'nota-ajuste',
} as const;

export const documentsRoutes: Routes = [
  {
    path: 'documentos',
    canActivate: [roleGuard(DOCUMENT_READER_ROLES), companyGuard],
    resolve: { texts: documentsTextsResolver },
    children: [
      {
        path: '',
        pathMatch: 'full',
        loadComponent: () => loadFeature().then((m) => m.DocumentListPage),
      },
      {
        path: 'nuevo',
        canActivate: [scopeGuard(...INVOICE_ISSUE_SCOPES)],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => loadFeature().then((m) => m.InvoiceIssuePage),
      },
      {
        path: 'documento-soporte',
        canActivate: [scopeGuard(ISSUE_SCOPE), planFamilyGuard('support_document')],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => loadFeature().then((m) => m.SupportDocumentIssuePage),
      },
      ...(['credit', 'debit', 'adjustment'] as const).map((kind) => ({
        path: NOTE_PATHS[kind],
        data: { kind },
        canActivate:
          kind === 'adjustment'
            ? [scopeGuard(...NOTE_SCOPES[kind]), planFamilyGuard('support_document')]
            : [scopeGuard(...NOTE_SCOPES[kind])],
        canDeactivate: [unsavedChangesGuard],
        loadComponent: () => loadFeature().then((m) => m.NoteIssuePage),
      })),
      {
        path: 'recibidos',
        canActivate: [planFamilyGuard('events')],
        loadComponent: () => loadFeature().then((m) => m.ReceivedDocumentListPage),
      },
      {
        path: 'recibidos/:id',
        canActivate: [planFamilyGuard('events')],
        loadComponent: () => loadFeature().then((m) => m.ReceivedDocumentDetailPage),
      },
      {
        path: ':id',
        loadComponent: () => loadFeature().then((m) => m.DocumentDetailPage),
      },
    ],
  },
];
