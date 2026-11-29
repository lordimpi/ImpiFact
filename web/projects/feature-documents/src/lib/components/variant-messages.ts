import { ValidationError } from '@angular/forms/signals';

/*
 * Message under a field of an invoice variant (AIU, mandate, transport and export), as the health card shows its own:
 * nothing until the person leaves the field or tries to issue; then the Api's own message or the feature text of the
 * client rule (`issue.variantErrors.*`).
 */

export interface VariantFieldState {
  touched(): boolean;
  errors(): readonly ValidationError[];
}

/** Translates a key under `documents.issue.variantErrors`. */
export type VariantErrorText = (key: string, params?: Record<string, string>) => string;

/** Rule kinds with their own text, besides `required` (each field names its own) and `maxLength`. */
const RULE_KEYS: Readonly<Record<string, string>> = {
  nit: 'nit',
  digits: 'digits',
  wholeNumber: 'wholeNumber',
  positive: 'positive',
};

/** First error of a field as text; `requiredKey` is the key of its «required» message. */
export function variantFieldMessage(
  state: VariantFieldState,
  text: VariantErrorText,
  requiredKey?: string,
): string | null {
  const error = state.touched() ? state.errors()[0] : undefined;
  if (!error) return null;
  if (error.kind === 'required') {
    return requiredKey ? text(requiredKey) : null;
  }
  if (error.kind === 'maxLength') {
    return text('maxLength', {
      max: String((error as { maxLength?: number }).maxLength ?? ''),
    });
  }
  const key = RULE_KEYS[error.kind];
  return key ? text(key) : (error.message ?? null);
}
