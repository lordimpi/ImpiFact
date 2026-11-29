import { computed } from '@angular/core';
import { FieldTree, submit } from '@angular/forms/signals';
import { PlacedServerErrors } from './server-errors';
import { FieldErrors, IssueBody, VariantFields } from './variant-models';

/**
 * The form of a variant card as the page uses it: its validity, the body with its fields and the submission that puts
 * the Api's 422 errors on them (`place`). Only the deferred cards import this file.
 */
export function variantFieldsOf<Model>(
  tree: FieldTree<Model>,
  apply: (body: IssueBody) => IssueBody,
  place: (errors: FieldErrors) => PlacedServerErrors,
): VariantFields {
  return {
    valid: computed(() => tree().valid()),
    dirty: computed(() => tree().dirty()),
    apply,
    submit: async (send) => {
      await submit(tree, { action: () => send(place) });
    },
  };
}
