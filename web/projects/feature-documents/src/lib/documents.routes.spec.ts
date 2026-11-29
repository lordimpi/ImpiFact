import { renderDocumentsRoute } from './testing/documents-testing';

/*
 * Guards of the documents routes for the staff roles of phase 7b (S5.1): every staff role reads, the billing assistant
 * issues invoices and their notes with `invoices:write` but not the support document family, and the accountant only
 * reads. The guards only hide screens; the API decides.
 */
describe('documents routes (staff roles)', () => {
  const assistant = { roles: ['billing_assistant'], scopes: ['documents:read', 'invoices:write'] };
  const accountant = { roles: ['accountant'], scopes: ['documents:read'] };

  it.each(['/documentos/nuevo', '/documentos/nota-credito', '/documentos/nota-debito'])(
    'lets the billing assistant open %s',
    async (url) => {
      const { router } = await renderDocumentsRoute(url, assistant);

      expect(router.url).toBe(url);
    },
  );

  it.each(['/documentos/documento-soporte', '/documentos/nota-ajuste'])(
    'sends the billing assistant from %s to the home page',
    async (url) => {
      const { router } = await renderDocumentsRoute(url, assistant);

      expect(router.url).toBe('/');
    },
  );

  it('lets the accountant open the documents list', async () => {
    const { router } = await renderDocumentsRoute('/documentos', accountant);

    expect(router.url).toBe('/documentos');
  });

  it.each(['/documentos/nuevo', '/documentos/nota-credito', '/documentos/documento-soporte'])(
    'sends the accountant from %s to the home page',
    async (url) => {
      const { router } = await renderDocumentsRoute(url, accountant);

      expect(router.url).toBe('/');
    },
  );

  it('still lets the seller open the support document', async () => {
    const { router } = await renderDocumentsRoute('/documentos/documento-soporte', {
      roles: ['seller'],
      scopes: ['documents:read', 'documents:write'],
    });

    expect(router.url).toBe('/documentos/documento-soporte');
  });

  it('keeps a customer of the portal out of the documents pages', async () => {
    const { router } = await renderDocumentsRoute('/documentos', {
      roles: ['customer'],
      scopes: ['documents:read'],
    });

    expect(router.url).toBe('/');
  });
});
