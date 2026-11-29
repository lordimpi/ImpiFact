import {
  COMPANY_MANAGER_ROLES,
  DOCUMENT_READER_ROLES,
  PLAN_READER_ROLES,
  ISSUER_ROLES,
  STAFF_ROLES,
  canIssueInvoices,
  hasAnyScope,
} from './staff-roles';

const holder = (scopes: string[]) => ({ hasScope: (scope: string) => scopes.includes(scope) });

describe('staff roles', () => {
  it('lists the five staff roles of a company, strongest first', () => {
    expect([...STAFF_ROLES]).toEqual([
      'owner',
      'admin',
      'seller',
      'billing_assistant',
      'accountant',
    ]);
  });

  it('lets the owner and the administrator manage the company', () => {
    expect(COMPANY_MANAGER_ROLES).toEqual(['owner', 'admin']);
  });

  it('lets every staff role read documents and every role but the accountant issue', () => {
    expect(DOCUMENT_READER_ROLES).toEqual([...STAFF_ROLES]);
    expect(ISSUER_ROLES).toEqual(['owner', 'admin', 'seller', 'billing_assistant']);
  });

  it('lets the owner, the administrator and the accountant read the plan', () => {
    expect(PLAN_READER_ROLES).toEqual(['owner', 'admin', 'accountant']);
  });

  it('issues invoices with documents:write or invoices:write, never with documents:read only', () => {
    expect(canIssueInvoices(holder(['documents:write']))).toBe(true);
    expect(canIssueInvoices(holder(['invoices:write']))).toBe(true);
    expect(canIssueInvoices(holder(['documents:read']))).toBe(false);
    expect(hasAnyScope(holder(['config:write']), ['documents:write', 'invoices:write'])).toBe(
      false,
    );
  });
});
