import { NAV_GROUPS, activeNavPath, navItemAllowed } from './nav-items';

const ITEMS = NAV_GROUPS.flatMap((group) => group.items);

describe('activeNavPath', () => {
  it('marks only the home entry on the root path', () => {
    expect(activeNavPath(ITEMS, '/')).toBe('/');
  });

  it('marks the most specific entry of a nested path', () => {
    expect(activeNavPath(ITEMS, '/documentos/nuevo')).toBe('/documentos/nuevo');
    expect(activeNavPath(ITEMS, '/empresa/produccion')).toBe('/empresa/produccion');
    expect(activeNavPath(ITEMS, '/empresa/usuarios')).toBe('/empresa/usuarios');
  });

  it('marks the parent entry of a page without its own entry', () => {
    expect(activeNavPath(ITEMS, '/documentos/doc-1')).toBe('/documentos');
    expect(activeNavPath(ITEMS, '/clientes/nuevo')).toBe('/clientes');
  });

  it('does not take a path that only shares a prefix', () => {
    expect(activeNavPath(ITEMS, '/empresas/seleccionar')).toBeNull();
  });

  it('only marks entries that are shown', () => {
    const visible = ITEMS.filter((item) => item.path !== '/documentos/nuevo');
    expect(activeNavPath(visible, '/documentos/nuevo')).toBe('/documentos');
  });
});

/** Paths of the menu a company session with `roles` and `scopes` sees. */
function menuOf(roles: string[], scopes: string[]): string[] {
  const access = {
    isAuthenticated: () => true,
    hasRole: (...wanted: string[]) => wanted.some((role) => roles.includes(role)),
    hasScope: (scope: string) => scopes.includes(scope),
  };
  return ITEMS.filter((item) => navItemAllowed(item, access)).map((item) => item.path);
}

describe('navItemAllowed (phase 7b staff roles)', () => {
  const manager = [
    '/',
    '/documentos/nuevo',
    '/documentos/nota-credito',
    '/documentos/nota-debito',
    '/documentos/documento-soporte',
    '/documentos',
    '/documentos/recibidos',
    '/clientes',
    '/productos',
    '/empresa',
    '/empresa/produccion',
    '/empresa/usuarios',
    '/empresa/respaldos',
    '/llaves-api',
    '/plan',
    '/notificaciones',
  ];

  it('shows the owner and the administrator every company entry', () => {
    const scopes = ['documents:read', 'documents:write', 'config:write'];
    expect(menuOf(['owner'], scopes)).toEqual(manager);
    expect(menuOf(['admin'], scopes)).toEqual(manager);
  });

  it('keeps the seller menu as it was: issuing, documents, masters and notifications', () => {
    expect(menuOf(['seller'], ['documents:read', 'documents:write'])).toEqual([
      '/',
      '/documentos/nuevo',
      '/documentos/nota-credito',
      '/documentos/nota-debito',
      '/documentos/documento-soporte',
      '/documentos',
      '/documentos/recibidos',
      '/clientes',
      '/productos',
      '/notificaciones',
    ]);
  });

  it('shows the billing assistant invoices and notes but no support document nor settings', () => {
    expect(menuOf(['billing_assistant'], ['documents:read', 'invoices:write'])).toEqual([
      '/',
      '/documentos/nuevo',
      '/documentos/nota-credito',
      '/documentos/nota-debito',
      '/documentos',
      '/documentos/recibidos',
      '/clientes',
      '/productos',
      '/notificaciones',
    ]);
  });

  it('still hides the families the plan does not include, whatever the role', () => {
    const access = {
      isAuthenticated: () => true,
      hasRole: (...wanted: string[]) => wanted.includes('admin'),
      hasScope: (scope: string) => ['documents:read', 'documents:write'].includes(scope),
    };
    const plan = { includes: (family: string) => family === 'invoice' };
    const paths = ITEMS.filter((item) => navItemAllowed(item, access, plan)).map(
      (item) => item.path,
    );

    expect(paths).toContain('/documentos/nuevo');
    expect(paths).not.toContain('/documentos/documento-soporte');
    expect(paths).not.toContain('/documentos/recibidos');
  });

  it('shows the accountant only what it reads: documents, plan and notifications', () => {
    expect(menuOf(['accountant'], ['documents:read'])).toEqual([
      '/',
      '/documentos',
      '/documentos/recibidos',
      '/plan',
      '/notificaciones',
    ]);
  });
});
