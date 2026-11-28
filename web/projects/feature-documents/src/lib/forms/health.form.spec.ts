import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  HealthModel,
  buildHealthFields,
  contributionTotals,
  createHealthForm,
  emptyHealth,
  emptyPatient,
  healthServerErrors,
  usersRule,
} from './health.form';

/** A filled health section with the shared Collection data; `overrides` change any field. */
function health(overrides: Partial<HealthModel> = {}): HealthModel {
  return {
    ...emptyHealth(),
    enabled: true,
    periodStart: '2026-11-01',
    periodEnd: '2026-11-14',
    operationId: '1',
    providerCode: '1100100001',
    paymentMethodId: '4',
    coverageId: '16',
    agreement: 'contract',
    contractNumber: 'CUCON-0001',
    ...overrides,
  };
}

function healthForm(model: HealthModel) {
  return TestBed.runInInjectionContext(() => createHealthForm(signal(model)));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

describe('health form', () => {
  describe('body', () => {
    it('sends no health_fields while the section is off', () => {
      expect(buildHealthFields(emptyHealth())).toBeUndefined();
      expect(buildHealthFields(health({ enabled: false }))).toBeUndefined();
    });

    it('sends the period, the operation and one user with the shared data', () => {
      expect(buildHealthFields(health())).toEqual({
        invoice_period_start_date: '2026-11-01',
        invoice_period_end_date: '2026-11-14',
        health_type_operation_id: 1,
        users_info: [
          {
            provider_code: '1100100001',
            health_contracting_payment_method_id: 4,
            health_coverage_id: 16,
            contract_number: 'CUCON-0001',
          },
        ],
      });
    });

    it('copies the shared data to every patient and leaves out their empty fields', () => {
      const body = buildHealthFields(
        health({
          operationId: '2',
          patients: [
            { identificationNumber: ' 1010 ', firstName: 'Ana', surname: 'Ruiz' },
            { ...emptyPatient(), identificationNumber: '2020' },
          ],
        }),
      );

      expect(body?.health_type_operation_id).toBe(2);
      const shared = {
        provider_code: '1100100001',
        health_contracting_payment_method_id: 4,
        health_coverage_id: 16,
        contract_number: 'CUCON-0001',
      };
      expect(body?.users_info).toEqual([
        { ...shared, identification_number: '1010', first_name: 'Ana', surname: 'Ruiz' },
        { ...shared, identification_number: '2020' },
      ]);
    });

    it('sends the policy or the reason without contract, never the contract with them', () => {
      const policy = buildHealthFields(
        health({ agreement: 'policy', policyNumber: 'SOAT-77', withoutContractId: '2' }),
      );
      expect(policy?.users_info?.[0]).toEqual({
        provider_code: '1100100001',
        health_contracting_payment_method_id: 4,
        health_coverage_id: 16,
        policy_number: 'SOAT-77',
        health_invoice_without_contract_id: 2,
      });

      const none = buildHealthFields(health({ agreement: 'none', withoutContractId: '7' }));
      expect(none?.users_info?.[0]).toEqual({
        provider_code: '1100100001',
        health_contracting_payment_method_id: 4,
        health_coverage_id: 16,
        health_invoice_without_contract_id: 7,
      });

      // A reason chosen before switching to a contract is not sent with it.
      const contract = buildHealthFields(health({ withoutContractId: '7', policyNumber: 'X' }));
      expect(contract?.users_info?.[0]).not.toHaveProperty('health_invoice_without_contract_id');
      expect(contract?.users_info?.[0]).not.toHaveProperty('policy_number');
    });

    it('sends no users for the collection operation (SS-Recaudo)', () => {
      const body = buildHealthFields(
        health({ operationId: '5', patients: [{ ...emptyPatient(), firstName: 'Ana' }] }),
      );

      expect(body).toEqual({
        invoice_period_start_date: '2026-11-01',
        invoice_period_end_date: '2026-11-14',
        health_type_operation_id: 5,
      });
    });

    it('sends users for SS-SinAporte only when the person chose to include them', () => {
      expect(buildHealthFields(health({ operationId: '7' }))).not.toHaveProperty('users_info');
      expect(
        buildHealthFields(health({ operationId: '7', includeUsers: true }))?.users_info,
      ).toHaveLength(1);
    });
  });

  describe('users rule', () => {
    it('requires users with the extension, forbids them in SS-Recaudo and makes them optional in SS-SinAporte', () => {
      expect(['1', '2', '3', '4', '6'].map(usersRule)).toEqual([
        'required',
        'required',
        'required',
        'required',
        'required',
      ]);
      expect(usersRule('5')).toBe('forbidden');
      expect(usersRule('7')).toBe('optional');
      expect(usersRule('')).toBeNull();
    });
  });

  describe('user contribution (copay)', () => {
    const TOTALS = {
      line_extension_amount: '1500000.00',
      tax_exclusive_amount: '1500000.00',
      tax_inclusive_amount: '1785000.00',
      allowance_total_amount: '0.00',
      charge_total_amount: '0.00',
      pre_paid_amount: '0.00',
      payable_amount: '1785000.00',
    };
    const copay = (amount: number | null, concept = '1') =>
      health({
        contributionConceptId: concept,
        contributionAmount: amount,
        contributionDate: '2026-11-14',
      });

    it('takes the contribution off the payable amount in exact cents', () => {
      expect(contributionTotals(TOTALS, copay(3300))).toEqual({
        ...TOTALS,
        pre_paid_amount: '3300.00',
        payable_amount: '1781700.00',
      });
      expect(
        contributionTotals({ ...TOTALS, payable_amount: 0.3 }, copay(0.1))?.payable_amount,
      ).toBe('0.20');
    });

    it('leaves the server totals as they are without a contribution or with the section off', () => {
      expect(contributionTotals(TOTALS, health())).toBe(TOTALS);
      expect(contributionTotals(TOTALS, { ...copay(3300), enabled: false })).toBe(TOTALS);
    });

    it('returns null when the contribution is larger than the payable amount', () => {
      expect(contributionTotals(TOTALS, copay(1785000.01))).toBeNull();
    });

    it('requires a positive amount with two decimals and the date once a concept is chosen', () => {
      const none = healthForm(health());
      expect(kinds(none.contributionAmount())).toEqual([]);
      expect(kinds(none.contributionDate())).toEqual([]);

      const empty = healthForm(health({ contributionConceptId: '2' }));
      expect(kinds(empty.contributionAmount())).toEqual(['required']);
      expect(kinds(empty.contributionDate())).toEqual(['required']);

      expect(kinds(healthForm(copay(0)).contributionAmount())).toEqual(['contributionAmount']);
      expect(kinds(healthForm(copay(10.555)).contributionAmount())).toEqual(['contributionAmount']);
      expect(kinds(healthForm(copay(10.55)).contributionAmount())).toEqual([]);
    });
  });

  describe('validation', () => {
    it('checks nothing while the section is off', () => {
      expect(healthForm(emptyHealth())().valid()).toBe(true);
    });

    it('requires the period and the operation when the section is on', () => {
      const form = healthForm({ ...emptyHealth(), enabled: true });

      expect(kinds(form.periodStart())).toEqual(['required']);
      expect(kinds(form.periodEnd())).toEqual(['required']);
      expect(kinds(form.operationId())).toEqual(['required']);
    });

    it('does not accept a period that ends before it starts', () => {
      const form = healthForm(health({ periodStart: '2026-11-14', periodEnd: '2026-11-01' }));

      expect(kinds(form.periodEnd())).toEqual(['periodOrder']);
    });

    it('requires the provider, payment method and coverage only when users are sent', () => {
      const empty = { providerCode: '', paymentMethodId: '', coverageId: '' };

      const required = healthForm(health({ ...empty, operationId: '1' }));
      expect(kinds(required.providerCode())).toEqual(['required']);
      expect(kinds(required.paymentMethodId())).toEqual(['required']);
      expect(kinds(required.coverageId())).toEqual(['required']);

      const collection = healthForm(health({ ...empty, operationId: '5' }));
      expect(collection().valid()).toBe(true);

      const optional = healthForm(health({ ...empty, operationId: '7' }));
      expect(optional().valid()).toBe(true);
      const included = healthForm(health({ ...empty, operationId: '7', includeUsers: true }));
      expect(kinds(included.providerCode())).toEqual(['required']);
    });

    it('requires the contract or the policy number that the person chose', () => {
      expect(kinds(healthForm(health({ contractNumber: '' })).contractNumber())).toEqual([
        'required',
      ]);
      const policy = healthForm(health({ agreement: 'policy', contractNumber: '' }));
      expect(kinds(policy.policyNumber())).toEqual(['required']);
      expect(kinds(policy.contractNumber())).toEqual([]);
      expect(healthForm(health({ agreement: 'none', contractNumber: '' }))().valid()).toBe(true);
    });

    it('limits the lengths the API accepts', () => {
      const form = healthForm(
        health({
          providerCode: '1'.repeat(31),
          patients: [
            { identificationNumber: '9'.repeat(31), firstName: 'A'.repeat(61), surname: '' },
          ],
        }),
      );

      expect(kinds(form.providerCode())).toEqual(['maxLength']);
      expect(kinds(form.patients[0]!.identificationNumber())).toEqual(['maxLength']);
      expect(kinds(form.patients[0]!.firstName())).toEqual(['maxLength']);
    });
  });

  describe('server errors', () => {
    it('puts each health error on its panel field and says which ones it placed', () => {
      const form = healthForm(
        health({ patients: [emptyPatient(), { ...emptyPatient(), identificationNumber: 'x' }] }),
      );

      const { errors, placed } = healthServerErrors(form, {
        'health_fields.invoice_period_end_date': ['El fin va después del inicio.'],
        'health_fields.users_info.0.provider_code': ['Prestador inválido.'],
        'health_fields.users_info.1.provider_code': ['Prestador distinto.'],
        'health_fields.users_info[1].identification_number': ['Documento muy largo.'],
        'health_fields.users_info': ['Faltan usuarios.'],
        'invoice_lines.0.code': ['Otro error.'],
      });

      const where = errors.map((error) => [error.fieldTree, error.message]);
      expect(where).toEqual([
        [form.periodEnd, 'El fin va después del inicio.'],
        [form.providerCode, 'Prestador inválido.'],
        [form.patients[1]!.identificationNumber, 'Documento muy largo.'],
        [form.operationId, 'Faltan usuarios.'],
      ]);
      expect(errors.every((error) => error.kind === 'server')).toBe(true);
      expect(placed).toEqual([
        'health_fields.invoice_period_end_date',
        'health_fields.users_info.0.provider_code',
        'health_fields.users_info.1.provider_code',
        'health_fields.users_info[1].identification_number',
        'health_fields.users_info',
      ]);
    });

    it('keeps the error of a patient the panel does not show in the general notice', () => {
      const form = healthForm(health());

      const { errors, placed } = healthServerErrors(form, {
        'health_fields.users_info.0.first_name': ['Nombre muy largo.'],
      });

      expect(errors).toEqual([]);
      expect(placed).toEqual([]);
    });
  });
});
