import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Un mes del gráfico, con los textos ya traducidos. */
export interface MonthBar {
  key: string;
  /** Month and year for the table and the bar title («oct. 2026»). */
  label: string;
  /** Month only, under the bar where twelve columns leave little room («oct»). */
  shortLabel: string;
  total: number;
  /** Detalle del mes para el cursor y la tabla («oct. 2026: 55 documentos (…)»). */
  title: string;
  invoice: number;
  creditNote: number;
  debitNote: number;
  supportDocument: number;
  adjustmentNote: number;
  other: number;
}

export interface MonthChartLabels {
  /** Resumen del gráfico para el lector de pantalla. */
  chart: string;
  showTable: string;
  tableCaption: string;
  month: string;
  invoice: string;
  creditNote: string;
  debitNote: string;
  supportDocument: string;
  adjustmentNote: string;
  other: string;
  total: string;
}

/**
 * Barras de documentos por mes (componente de presentación). Una sola serie (el total del mes, con facturas, notas y
 * documentos soporte), así que no lleva leyenda: el título de la tarjeta la nombra; el detalle por tipo va en el
 * título de cada barra y en la tabla. Son barras de CSS (sin librería de gráficos, para no pesar en el bundle); el gráfico tiene
 * un nombre accesible con el resumen y los números exactos van en una tabla que se despliega.
 */
@Component({
  selector: 'feat-month-chart',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="chart" role="img" [attr.aria-label]="labels().chart">
      @for (bar of bars(); track bar.key) {
        <div class="chart-column" [title]="bar.title">
          <span class="chart-value" aria-hidden="true">{{ bar.total > 0 ? bar.total : '' }}</span>
          <div class="chart-track" aria-hidden="true">
            <div class="chart-bar" [style.block-size.%]="height(bar.total)"></div>
          </div>
          <span class="chart-label" aria-hidden="true">{{ bar.shortLabel }}</span>
        </div>
      }
    </div>
    <details class="chart-details">
      <summary>{{ labels().showTable }}</summary>
      <!-- Focusable so keyboard users can scroll the table sideways when it is wider than the screen. -->
      <div
        class="chart-table-scroll"
        tabindex="0"
        role="region"
        [attr.aria-label]="labels().tableCaption"
      >
        <table class="chart-table">
          <caption>
            {{
              labels().tableCaption
            }}
          </caption>
          <thead>
            <tr>
              <th scope="col">{{ labels().month }}</th>
              <th scope="col">{{ labels().invoice }}</th>
              <th scope="col">{{ labels().creditNote }}</th>
              <th scope="col">{{ labels().debitNote }}</th>
              <th scope="col">{{ labels().supportDocument }}</th>
              <th scope="col">{{ labels().adjustmentNote }}</th>
              <th scope="col">{{ labels().other }}</th>
              <th scope="col">{{ labels().total }}</th>
            </tr>
          </thead>
          <tbody>
            @for (bar of bars(); track bar.key) {
              <tr>
                <th scope="row">{{ bar.label }}</th>
                <td>{{ bar.invoice }}</td>
                <td>{{ bar.creditNote }}</td>
                <td>{{ bar.debitNote }}</td>
                <td>{{ bar.supportDocument }}</td>
                <td>{{ bar.adjustmentNote }}</td>
                <td>{{ bar.other }}</td>
                <td>{{ bar.total }}</td>
              </tr>
            }
          </tbody>
        </table>
      </div>
    </details>
  `,
  styles: `
    .chart {
      display: grid;
      grid-template-columns: repeat(12, minmax(0, 1fr));
      gap: var(--if-space-1);
      align-items: end;
      block-size: 13rem;
    }
    .chart-column {
      display: flex;
      flex-direction: column;
      align-items: stretch;
      block-size: 100%;
      min-inline-size: 0;
    }
    .chart-value,
    .chart-label {
      font-size: var(--if-font-size-xs);
      color: var(--if-color-text-muted);
      text-align: center;
      white-space: nowrap;
      overflow: hidden;
      text-overflow: ellipsis;
    }
    .chart-value {
      min-block-size: 1.5em;
      font-weight: var(--if-font-weight-medium);
      color: var(--if-color-text);
    }
    .chart-label {
      padding-block-start: var(--if-space-1);
    }
    .chart-track {
      display: flex;
      flex: 1;
      align-items: flex-end;
      background: linear-gradient(var(--if-color-border-subtle) 1px, transparent 1px) 0 0 / 100% 25%;
      border-block-end: 1px solid var(--if-color-border-emphasis);
    }
    .chart-bar {
      inline-size: 100%;
      max-inline-size: 2.25rem;
      margin-inline: auto;
      background: var(--if-color-primary);
      border-radius: var(--if-radius-sm) var(--if-radius-sm) 0 0;
    }
    .chart-column:hover .chart-bar {
      background: var(--if-color-primary-hover);
    }
    .chart-details {
      margin-block-start: var(--if-space-3);
      font-size: var(--if-font-size-sm);
    }
    .chart-details summary {
      inline-size: fit-content;
      font-weight: var(--if-font-weight-medium);
      color: var(--if-color-primary);
      cursor: pointer;
    }
    .chart-table-scroll {
      margin-block-start: var(--if-space-2);
      overflow-x: auto;
    }
    .chart-table-scroll:focus-visible {
      outline: 2px solid var(--if-color-primary);
      outline-offset: 2px;
    }
    .chart-table thead th {
      color: var(--if-color-text-muted);
      background: var(--if-color-surface);
    }
    .chart-table {
      inline-size: 100%;
      border-collapse: collapse;
      font-size: var(--if-font-size-sm);
    }
    .chart-table caption {
      text-align: start;
      font-weight: var(--if-font-weight-medium);
    }
    .chart-table th,
    .chart-table td {
      padding: var(--if-space-1) var(--if-space-2);
      border-block-end: 1px solid var(--if-color-border);
      text-align: end;
    }
    .chart-table th:first-child {
      text-align: start;
      white-space: nowrap;
    }
  `,
})
export class MonthChartComponent {
  readonly bars = input.required<readonly MonthBar[]>();
  readonly labels = input.required<MonthChartLabels>();

  private readonly max = computed(() => Math.max(0, ...this.bars().map((bar) => bar.total)));

  /** Alto de la barra en porcentaje del mes más alto; un mes con documentos nunca queda invisible. */
  protected height(total: number): number {
    const max = this.max();
    if (max === 0 || total <= 0) {
      return 0;
    }
    return Math.max(2, (total / max) * 100);
  }
}
