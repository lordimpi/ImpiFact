import {
  DOCUMENTS_WRITE_SCOPE,
  DOCUMENT_READER_ROLES,
  INVOICE_ISSUE_SCOPES,
  ISSUER_ROLES,
  type PlanFamily,
} from '@impifact/core';
import { API_KEYS_ROLES } from '@impifact/feature-api-keys';
import { COMPANY_ROLES } from '@impifact/feature-companies';
import { MASTERS_ROLES } from '@impifact/feature-masters';
import { NOTIFICATIONS_ROLES } from '@impifact/feature-notifications';
import { PLANS_ROLES } from '@impifact/feature-plans';
import { PLATFORM_ROLES, PLATFORM_SCOPE } from '@impifact/feature-platform';

/** Main menu entry; without `roles` anyone sees it, with `roles` only a session with one of them (section 7). */
export interface NavItem {
  path: string;
  /** Text key under `nav.*`. */
  label: string;
  /** SVG path (24x24 viewBox, stroked) of the entry icon. */
  icon: string;
  roles?: readonly string[];
  /** Token scope the entry also needs (for example `platform:*`, only present without an active company). */
  scope?: string;
  /** Token scopes of which the entry needs at least one (issuing invoices: `documents:write` or `invoices:write`). */
  scopes?: readonly string[];
  /** Plan family the entry belongs to; hidden when the current plan does not include it (phase 7b, S2.1). */
  family?: PlanFamily;
}

/** What the menu needs from the session to decide which entries to show. */
export interface NavAccess {
  isAuthenticated(): boolean;
  hasRole(...roles: string[]): boolean;
  hasScope(scope: string): boolean;
}

/** What the menu needs from the current plan: whether it includes a family. */
export interface NavPlanFamilies {
  includes(family: PlanFamily): boolean;
}

/** Section of the sidebar; without `label` it has no heading. Empty sections are hidden. */
export interface NavGroup {
  /** Text key under `navGroups.*`. */
  label?: string;
  items: readonly NavItem[];
}

/*
 * Staff roles of phase 7b (S5.1): every staff role reads documents; issuing invoices and their notes needs
 * `documents:write` or `invoices:write` (the billing assistant has the second), and the support document
 * `documents:write`. The accountant only reads.
 */

const ICONS = {
  home: 'M3 11l9-8 9 8M5 10v10h14V10',
  invoice: 'M6 3h9l4 4v14H6zM14 3v5h5M9 13h7M9 17h5',
  note: 'M5 4h14v16H5zM9 9h6M9 13h6',
  supportDocument: 'M3 4h2l2.4 11h10.8L21 7H6.2M9 20h.01M17 20h.01',
  documents: 'M4 6h16M4 12h16M4 18h10',
  receivedDocuments: 'M4 13h4l2 3h4l2-3h4M4 13l2-8h12l2 8v6H4zM12 3v7M9 7l3 3 3-3',
  customers: 'M16 19v-1a4 4 0 0 0-8 0v1M12 11a3 3 0 1 0 0-6 3 3 0 0 0 0 6M20 19v-1a3 3 0 0 0-2-2.8',
  products: 'M4 8l8-4 8 4v8l-8 4-8-4zM4 8l8 4 8-4M12 12v8',
  company: 'M4 20V6l8-3v17M12 9h8v11M8 9v.01M8 13v.01M16 13v.01M16 17v.01M2 20h20',
  production: 'M5 13l4 4L19 7',
  users:
    'M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2M9 11a4 4 0 1 0 0-8 4 4 0 0 0 0 8M22 21v-2a4 4 0 0 0-3-3.87M16 3.13a4 4 0 0 1 0 7.75',
  apiKeys: 'M15 7a4 4 0 1 1-3.9 5H3v3h3v3h3v-3h2.1A4 4 0 0 1 15 7',
  plan: 'M4 6h16v12H4zM4 10h16',
  notifications: 'M18 16V11a6 6 0 0 0-12 0v5l-2 2h16zM10 21h4',
  monitoring: 'M3 12h4l3-8 4 16 3-8h4',
  auditLogs: 'M9 3h6v3H9zM7 4H5v17h14V4h-2M9 11h6M9 15h6M9 19h3',
  backups: 'M4 7h16v4H4zM5 11v8h14v-8M10 15h4',
} as const;

/** Sidebar menu, grouped by section and filtered by role. Each feature adds its entries here. */
export const NAV_GROUPS: readonly NavGroup[] = [
  { items: [{ path: '/', label: 'nav.home', icon: ICONS.home }] },
  {
    label: 'navGroups.issue',
    items: [
      {
        path: '/documentos/nuevo',
        label: 'nav.newInvoice',
        icon: ICONS.invoice,
        roles: ISSUER_ROLES,
        scopes: INVOICE_ISSUE_SCOPES,
      },
      {
        path: '/documentos/nota-credito',
        label: 'nav.creditNote',
        icon: ICONS.note,
        roles: ISSUER_ROLES,
        scopes: INVOICE_ISSUE_SCOPES,
      },
      {
        path: '/documentos/nota-debito',
        label: 'nav.debitNote',
        icon: ICONS.note,
        roles: ISSUER_ROLES,
        scopes: INVOICE_ISSUE_SCOPES,
      },
      {
        path: '/documentos/documento-soporte',
        label: 'nav.supportDocument',
        icon: ICONS.supportDocument,
        roles: ISSUER_ROLES,
        scope: DOCUMENTS_WRITE_SCOPE,
        family: 'support_document',
      },
    ],
  },
  {
    label: 'navGroups.query',
    items: [
      {
        path: '/documentos',
        label: 'nav.documents',
        icon: ICONS.documents,
        roles: DOCUMENT_READER_ROLES,
      },
      {
        path: '/documentos/recibidos',
        label: 'nav.receivedDocuments',
        icon: ICONS.receivedDocuments,
        roles: DOCUMENT_READER_ROLES,
        // Received documents are where the company records its RADIAN events.
        family: 'events',
      },
      { path: '/clientes', label: 'nav.customers', icon: ICONS.customers, roles: MASTERS_ROLES },
      { path: '/productos', label: 'nav.products', icon: ICONS.products, roles: MASTERS_ROLES },
    ],
  },
  {
    label: 'navGroups.settings',
    items: [
      { path: '/empresa', label: 'nav.company', icon: ICONS.company, roles: COMPANY_ROLES },
      {
        path: '/empresa/produccion',
        label: 'nav.production',
        icon: ICONS.production,
        roles: COMPANY_ROLES,
      },
      {
        path: '/empresa/usuarios',
        label: 'nav.companyUsers',
        icon: ICONS.users,
        roles: COMPANY_ROLES,
      },
      {
        path: '/empresa/respaldos',
        label: 'nav.companyBackups',
        icon: ICONS.backups,
        roles: COMPANY_ROLES,
      },
      { path: '/llaves-api', label: 'nav.apiKeys', icon: ICONS.apiKeys, roles: API_KEYS_ROLES },
      { path: '/plan', label: 'nav.plan', icon: ICONS.plan, roles: PLANS_ROLES },
      {
        path: '/notificaciones',
        label: 'nav.notifications',
        icon: ICONS.notifications,
        roles: NOTIFICATIONS_ROLES,
      },
    ],
  },
  {
    label: 'navGroups.platform',
    items: [
      {
        path: '/plataforma/planes',
        label: 'nav.platformPlans',
        icon: ICONS.plan,
        roles: PLATFORM_ROLES,
        scope: PLATFORM_SCOPE,
      },
      {
        path: '/plataforma/empresas',
        label: 'nav.platformCompanies',
        icon: ICONS.company,
        roles: PLATFORM_ROLES,
        scope: PLATFORM_SCOPE,
      },
      {
        path: '/plataforma/monitoreo',
        label: 'nav.platformMonitoring',
        icon: ICONS.monitoring,
        roles: PLATFORM_ROLES,
        scope: PLATFORM_SCOPE,
      },
      {
        path: '/plataforma/logs',
        label: 'nav.platformAuditLogs',
        icon: ICONS.auditLogs,
        roles: PLATFORM_ROLES,
        scope: PLATFORM_SCOPE,
      },
    ],
  },
];

/**
 * Whether the session sees the entry: one of its roles (with a session), its scope or one of its scopes, and its plan
 * family when the current plan is given (without `plan`, families are not checked).
 */
export function navItemAllowed(item: NavItem, session: NavAccess, plan?: NavPlanFamilies): boolean {
  return (
    (!item.roles || (session.isAuthenticated() && session.hasRole(...item.roles))) &&
    (!item.scope || session.hasScope(item.scope)) &&
    (!item.scopes || item.scopes.some((scope) => session.hasScope(scope))) &&
    (!item.family || !plan || plan.includes(item.family))
  );
}

/**
 * Path of the entry that matches `path` best: the longest entry path that equals it or is a parent segment of it.
 * `/` only matches itself, so the home entry is not active everywhere.
 */
export function activeNavPath(items: readonly NavItem[], path: string): string | null {
  let best: string | null = null;
  for (const item of items) {
    const matches = item.path === path || (item.path !== '/' && path.startsWith(`${item.path}/`));
    if (matches && (best === null || item.path.length > best.length)) {
      best = item.path;
    }
  }
  return best;
}
