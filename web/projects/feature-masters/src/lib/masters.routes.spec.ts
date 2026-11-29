import { renderMastersRoute } from './testing/masters-testing';

/*
 * Guards of the masters for the staff roles of phase 7b (S5.1): whoever issues (owner, administrator, seller and
 * billing assistant) uses customers and products; the accountant only reads documents and is sent home.
 */
describe('masters routes (staff roles)', () => {
  it.each([['owner'], ['admin'], ['seller'], ['billing_assistant']])(
    'lets the %s open the customers',
    async (role) => {
      const { router } = await renderMastersRoute('/clientes', { roles: [role] });

      expect(router.url).toBe('/clientes');
    },
  );

  it.each(['/clientes', '/productos'])(
    'sends the accountant from %s to the home page',
    async (url) => {
      const { router } = await renderMastersRoute(url, { roles: ['accountant'] });

      expect(router.url).toBe('/');
    },
  );
});
