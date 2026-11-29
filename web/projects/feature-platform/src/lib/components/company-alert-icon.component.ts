import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { CompanyAlert } from '../state/company-filters';

/**
 * Icon of a company alert, the same on the filter cards and on the rows, so the cards work as the legend of the row
 * tags. Decorative: whoever places it gives the alert its name in text. Inline SVG drawn with `currentColor` (no
 * external file, CSP-safe); the color comes from the tone of the container.
 */
@Component({
  selector: 'feat-company-alert-icon',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg
      viewBox="0 0 24 24"
      width="16"
      height="16"
      fill="none"
      stroke="currentColor"
      stroke-width="2"
      stroke-linecap="round"
      stroke-linejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      @switch (alert()) {
        @case ('certificate_expired') {
          <circle cx="12" cy="12" r="9" />
          <path d="M9 9l6 6M15 9l-6 6" />
        }
        @case ('certificate_expiring') {
          <circle cx="12" cy="12" r="9" />
          <path d="M12 7v5l3 2" />
        }
        @case ('no_certificate') {
          <circle cx="12" cy="12" r="9" />
          <path d="M5.6 5.6l12.8 12.8" />
        }
        @case ('incomplete_setup') {
          <path d="M4 7h9M17 7h3M4 17h3M11 17h9" />
          <circle cx="15" cy="7" r="2" />
          <circle cx="9" cy="17" r="2" />
        }
        @case ('resolution_alert') {
          <path d="M7 3h7l4 4v14H7z" />
          <path d="M12 10v4M12 17h.01" />
        }
      }
    </svg>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
    }
  `,
})
export class CompanyAlertIconComponent {
  readonly alert = input.required<CompanyAlert>();
}
