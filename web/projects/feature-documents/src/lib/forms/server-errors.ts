import { FieldTree, ValidationError } from '@angular/forms/signals';

/*
 * The Api's 422 errors (`errors` of the problem, by request field) placed on the panel fields of an invoice variant,
 * as `healthServerErrors` does for the health section: `submit` shows them until the field changes, and `placed` lists
 * the Api keys that found a field so the page leaves only the rest in its general notice.
 */

export interface PlacedServerErrors {
  errors: ValidationError.WithFieldTree[];
  placed: string[];
}

/** `invoice_lines[1].x` and `invoice_lines.1.x` are the same path. */
function normalized(key: string): string {
  return key.replace(/\[(\d+)\]/g, '.$1');
}

/**
 * Each error on the field `fieldOf` finds for its (normalized) Api key; a field gets the first message that reaches it.
 */
export function placeServerErrors(
  fieldErrors: Readonly<Record<string, readonly string[]>>,
  fieldOf: (path: string) => FieldTree<unknown> | undefined,
): PlacedServerErrors {
  const errors: ValidationError.WithFieldTree[] = [];
  const placed: string[] = [];
  const taken = new Set<unknown>();
  for (const [key, messages] of Object.entries(fieldErrors)) {
    const message = messages[0];
    const target = message ? fieldOf(normalized(key)) : undefined;
    if (!target) continue;
    placed.push(key);
    if (taken.has(target)) continue;
    taken.add(target);
    errors.push({ kind: 'server', message, fieldTree: target });
  }
  return { errors, placed };
}

/** The line index and the field name of an `invoice_lines.N.field` path; `null` for any other path. */
export function lineFieldOf(path: string): { index: number; name: string } | null {
  const match = /^invoice_lines\.(\d+)\.(\w+)$/.exec(path);
  return match ? { index: Number(match[1]), name: match[2]! } : null;
}
