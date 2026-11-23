import {
  CalculateDocumentTotalsRequest,
  CalculatedTaxSubtotal,
  DocumentTotalsCalculation,
  IssueTestSetSupportDocument$Params,
} from '@impifact/api';

/*
 * Documento soporte de ejemplo para el set de pruebas de habilitación del documento soporte: la empresa (el emisor del
 * documento, que es quien compra) adquiere una unidad de un servicio de 10.000 pesos sin IVA, de contado y en
 * efectivo, a un proveedor ficticio residente no obligado a facturar. Como en la factura de prueba, el panel no
 * calcula nada: los totales salen de `calculateDocumentTotals` y el número lo asigna el Api con la resolución tipo 11
 * activa. Es la misma forma que arma el formulario del documento soporte (`buildSupportDocumentBody` de
 * feature-documents, que este feature no importa).
 */

const SUPPORT_DOCUMENT_TYPE_ID = 11;
/** Operación 23: adquisición a un residente (código `10`). */
const RESIDENT_OPERATION = 23;
/** Forma de generación y transmisión 1: por operación. */
const PER_OPERATION = 1;
const UNIT_PRICE = 10_000;
const IVA_TAX_ID = 1;
/** Unidad «94» del catálogo de unidades de medida. */
const UNIT_MEASURE_ID = 70;
/** Código estándar del producto: 999 (de uso interno del comprador). */
const OWN_ITEM_IDENTIFICATION = 4;
/** Forma de pago de contado y medio de pago en efectivo. */
const CASH_PAYMENT_FORM = 1;
const CASH_PAYMENT_METHOD = 10;

/**
 * Proveedor ficticio no obligado a facturar (NIT de ejemplo con su dígito de verificación). Sin correo: el set de
 * pruebas no envía correos.
 */
export const TEST_SELLER = {
  type_document_identification_id: 6,
  identification_number: '800000003',
  dv: '4',
  name: 'Proveedor de prueba no obligado a facturar',
  address: 'Calle 1 # 1-01',
  phone: '3000000000',
  merchant_registration: '0000-00',
  postal_zone_code: '110111',
  // A resident seller needs its city, department and country in the XML (DIAN rules DSAJ09 to DSAJ18a), which the API
  // writes from the municipality: Bogotá D.C. (code 11001) in the municipality catalog.
  municipality_id: 149,
};

export const TEST_SUPPORT_DOCUMENT_CALCULATION: CalculateDocumentTotalsRequest = {
  lines: [
    {
      quantity: 1,
      unit_price: UNIT_PRICE,
      free_of_charge: false,
      taxes: [{ tax_id: IVA_TAX_ID, percent: 0 }],
    },
  ],
};

/** Hoy en Colombia (`YYYY-MM-DD`): la fecha de la compra. */
export function todayInColombia(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'America/Bogota' }).format(now);
}

function taxEntry(tax: CalculatedTaxSubtotal) {
  const entry: Record<string, number | string> = {
    tax_id: tax.tax_id,
    tax_amount: tax.tax_amount,
    taxable_amount: tax.taxable_amount,
  };
  if (tax.percent !== null && tax.percent !== undefined) {
    entry['percent'] = tax.percent;
  }
  return entry;
}

/** Cuerpo de `issueTestSetSupportDocument` con los valores que calculó el servidor. */
export function buildTestSupportDocumentBody(
  calculation: DocumentTotalsCalculation,
  startDate: string = todayInColombia(),
): IssueTestSetSupportDocument$Params['body'] {
  const line = calculation.lines[0];
  return {
    type_document_id: SUPPORT_DOCUMENT_TYPE_ID,
    type_operation_id: RESIDENT_OPERATION,
    seller: { ...TEST_SELLER },
    payment_form: [{ payment_form_id: CASH_PAYMENT_FORM, payment_method_id: CASH_PAYMENT_METHOD }],
    legal_monetary_totals: calculation.legal_monetary_totals,
    tax_totals: calculation.tax_totals.flatMap((total) => total.tax_subtotals.map(taxEntry)),
    invoice_lines: [
      {
        unit_measure_id: UNIT_MEASURE_ID,
        invoiced_quantity: 1,
        base_quantity: 1,
        line_extension_amount: line?.line_extension_amount ?? null,
        free_of_charge_indicator: false,
        description: 'Servicio de prueba de habilitación',
        code: 'PRUEBA-DS-001',
        type_item_identification_id: OWN_ITEM_IDENTIFICATION,
        price_amount: UNIT_PRICE,
        tax_totals: (line?.tax_subtotals ?? []).map(taxEntry),
        type_generation_transmition_id: PER_OPERATION,
        start_date: startDate,
      },
    ],
  } as IssueTestSetSupportDocument$Params['body'];
}
