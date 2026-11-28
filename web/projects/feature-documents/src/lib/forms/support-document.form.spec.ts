import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  SupportDocumentModel,
  createSupportDocumentForm,
  emptySeller,
  emptySupportDocument,
  emptySupportLine,
  sellerBody,
  todayInColombia,
} from './support-document.form';

/** Form with `seller` and `operation` over the empty support document, inside an injection context. */
function sellerForm(seller: Partial<SupportDocumentModel['seller']>, operation = '23') {
  const model = signal<SupportDocumentModel>({
    ...emptySupportDocument('2026-11-22'),
    operation,
    seller: { ...emptySeller(), ...seller },
  });
  return TestBed.runInInjectionContext(() => createSupportDocumentForm(model));
}

const kinds = (field: { errors: () => readonly { kind: string }[] }) =>
  field.errors().map((error) => error.kind);

describe('support document form', () => {
  it('takes today in Colombia, five hours behind UTC', () => {
    expect(todayInColombia(new Date('2026-11-22T03:00:00Z'))).toBe('2026-11-21');
    expect(todayInColombia(new Date('2026-11-22T06:00:00Z'))).toBe('2026-11-22');
  });

  it('starts each line without IVA', () => {
    expect(emptySupportLine().taxPercent).toBe('0');
  });

  it('sends the postal code as text and the foreign place only for a non-resident seller', () => {
    const seller = {
      ...emptySeller(),
      identificationTypeId: '6',
      identificationNumber: ' 800000003 ',
      name: 'PROVEEDOR',
      postalZoneCode: '050001',
      countryId: '249',
      stateName: 'Florida',
      municipalityName: 'Miami',
    };

    expect(sellerBody(seller, false)).toEqual({
      type_document_identification_id: 6,
      identification_number: '800000003',
      name: 'PROVEEDOR',
      postal_zone_code: '050001',
    });
    expect(sellerBody(seller, true)).toEqual({
      type_document_identification_id: 6,
      identification_number: '800000003',
      name: 'PROVEEDOR',
      postal_zone_code: '050001',
      country_id: 249,
      state_name: 'Florida',
      municipality_name: 'Miami',
    });
  });

  it('sends the municipality of a resident seller and never of a non-resident one', () => {
    const seller = { ...emptySeller(), identificationTypeId: '6', municipalityId: '149' };

    expect(sellerBody(seller, false)).toEqual({
      type_document_identification_id: 6,
      municipality_id: 149,
    });
    expect(sellerBody(seller, true)).toEqual({ type_document_identification_id: 6 });
  });

  it('requires the municipality only for a resident seller', () => {
    expect(kinds(sellerForm({}, '23').seller.municipalityId())).toEqual(['required']);
    expect(kinds(sellerForm({}, '24').seller.municipalityId())).toEqual([]);
  });

  it('requires the six digits of a Colombian postal code only for a resident seller', () => {
    expect(kinds(sellerForm({ postalZoneCode: '19001' }, '23').seller.postalZoneCode())).toEqual([
      'colombianPostalCode',
    ]);
    expect(kinds(sellerForm({ postalZoneCode: '190001' }, '23').seller.postalZoneCode())).toEqual(
      [],
    );
    expect(kinds(sellerForm({ postalZoneCode: '10115' }, '24').seller.postalZoneCode())).toEqual(
      [],
    );
  });

  it('requires the modulo-11 check digit and only digits for a NIT', () => {
    const nit = { identificationTypeId: '6', identificationNumber: '1020304050' };

    expect(kinds(sellerForm(nit).seller.dv())).toEqual(['required']);
    expect(kinds(sellerForm({ ...nit, dv: '1' }).seller.dv())).toEqual(['checkDigit']);
    expect(kinds(sellerForm({ ...nit, dv: '8' }).seller.dv())).toEqual([]);
    expect(
      kinds(
        sellerForm({ ...nit, identificationNumber: '90012345A' }).seller.identificationNumber(),
      ),
    ).toEqual(['nitDigits']);
  });

  it('keeps the check digit optional for the other identification types', () => {
    const form = sellerForm({ identificationTypeId: '5', identificationNumber: 'AB1020304050' });

    expect(kinds(form.seller.dv())).toEqual([]);
    expect(kinds(form.seller.identificationNumber())).toEqual([]);
  });
});
