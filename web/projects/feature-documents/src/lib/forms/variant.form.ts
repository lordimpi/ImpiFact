import {
  issueAiuInvoice,
  issueExportInvoice,
  issueInvoice,
  issueMandateInvoice,
  issueTransportInvoice,
} from '@impifact/api';

/*
 * Invoice variants of the issue page. The standard invoice and the health sector (`health_fields`) use the national
 * invoice route; AIU, mandate, freight transport and export have their own Api routes with the same body plus their
 * fields (php-rules, sections 9 to 11). Each variant's fields live in its own form (`aiu.form.ts`, `mandate.form.ts`,
 * `transport.form.ts`, `export.form.ts`, `health.form.ts`).
 */

export const INVOICE_VARIANTS = [
  'standard',
  'aiu',
  'mandate',
  'transport',
  'export',
  'health',
] as const;

export type InvoiceVariant = (typeof INVOICE_VARIANTS)[number];

const ISSUE_OPERATIONS: Readonly<Record<InvoiceVariant, typeof issueInvoice>> = {
  standard: issueInvoice,
  aiu: issueAiuInvoice,
  mandate: issueMandateInvoice,
  transport: issueTransportInvoice,
  export: issueExportInvoice,
  health: issueInvoice,
};

/** The Api operation that issues the variant. */
export function issueOperationOf(variant: InvoiceVariant): typeof issueInvoice {
  return ISSUE_OPERATIONS[variant];
}

/**
 * Whether the Api can preview the variant: `previewInvoice` checks the rules of the national invoice only (type 1,
 * operation 10), so it previews the standard invoice and the health sector, not the other variants.
 */
export function hasPreview(variant: InvoiceVariant): boolean {
  return variant === 'standard' || variant === 'health';
}

export function isInvoiceVariant(value: string): value is InvoiceVariant {
  return (INVOICE_VARIANTS as readonly string[]).includes(value);
}
