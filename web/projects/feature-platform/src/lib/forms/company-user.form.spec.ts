import { COMPANY_USER_ROLES, companyUserBody, emptyCompanyUser } from './company-user.form';

describe('company user form of the platform', () => {
  it('offers the five staff roles of phase 7b, the owner first', () => {
    expect([...COMPANY_USER_ROLES]).toEqual([
      'owner',
      'admin',
      'seller',
      'billing_assistant',
      'accountant',
    ]);
  });

  it('keeps the owner as the first role of a new user and sends the role as chosen', () => {
    const model = {
      ...emptyCompanyUser(),
      email: ' a@b.test ',
      name: ' Ana ',
      password: 'clave-larga-1',
    };

    expect(emptyCompanyUser().role).toBe('owner');
    expect(companyUserBody({ ...model, role: 'billing_assistant' }, 'c-1')).toEqual({
      company_id: 'c-1',
      email: 'a@b.test',
      name: 'Ana',
      phone: null,
      password: 'clave-larga-1',
      role: 'billing_assistant',
    });
  });
});
