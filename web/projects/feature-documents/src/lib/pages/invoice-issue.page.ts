import { HttpContext } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { FormField, ValidationError, submit } from '@angular/forms/signals';
import { Router, RouterLink } from '@angular/router';
import {
  Api,
  CustomerResponse,
  DocumentTotalsCalculation,
  listCustomers,
  listProducts,
  previewInvoice,
} from '@impifact/api';
import {
  AppError,
  HasUnsavedChanges,
  IDEMPOTENCY_KEY,
  PlanFamiliesStore,
  SKIP_ERROR_TOAST,
  ToastStore,
} from '@impifact/core';
import {
  ButtonComponent,
  ButtonLinkDirective,
  CardActionsDirective,
  CardComponent,
  CheckboxComponent,
  DatePickerComponent,
  FieldComponent,
  InputDirective,
  NonNegativeDirective,
  PageTitleComponent,
  SelectComponent,
} from '@impifact/ui';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';
import { firstValueFrom, map } from 'rxjs';
import { AiuFieldsComponent } from '../components/aiu-fields.component';
import { ExportFieldsComponent } from '../components/export-fields.component';
import { HealthFieldsComponent } from '../components/health-fields.component';
import { MandateFieldsComponent } from '../components/mandate-fields.component';
import { TransportFieldsComponent } from '../components/transport-fields.component';
import { LineFieldsComponent } from '../components/line-fields.component';
import {
  PickerLabels,
  PickerOption,
  SearchPickerComponent,
} from '../components/search-picker.component';
import { TotalsPanelComponent } from '../components/totals-panel.component';
import { DOCUMENTS_I18N_SCOPE, provideDocumentsI18n } from '../documents-i18n';
import {
  CREDIT_PAYMENT_FORM,
  InvoiceLineModel,
  PAYMENT_FORMS,
  PAYMENT_METHODS,
  buildCalculationRequest,
  buildInvoiceBody,
  createInvoiceForm,
  emptyLine,
  lineFromProduct,
} from '../forms/invoice.form';
import { contributionTotals, createHealthForm, healthServerErrors } from '../forms/health.form';
import { PlacedServerErrors } from '../forms/server-errors';
import { FieldErrors, VariantFieldsStore } from '../forms/variant-models';
import {
  INVOICE_VARIANTS,
  InvoiceVariant,
  hasPreview,
  isInvoiceVariant,
  issueOperationOf,
} from '../forms/variant.form';
import { PdfPreviewComponent } from '../components/pdf-preview.component';
import { DocumentActions, previewProblem } from '../state/document-actions';
import { debouncedSearch } from '../state/debounced-search';
import { serverTotals } from '../state/server-totals';

const SEARCH_LIMIT = 10;
const silent = () => new HttpContext().set(SKIP_ERROR_TOAST, true);

/**
 * Emisión de factura (`/documentos/nuevo`, sección 8.1). Los totales e impuestos siempre vienen del servidor
 * (`calculateDocumentTotals`, pedido de nuevo cada vez que cambian las líneas) y «Emitir» manda esos mismos valores
 * con la `Idempotency-Key` generada al abrir el formulario: reintentar no emite dos veces. «Vista previa» manda el
 * mismo cuerpo a `previewInvoice` y abre el PDF sin número ni CUFE, sin gastar consecutivo. «Tipo de factura» elige la
 * variante (estándar, AIU, mandato, transporte de carga, exportación o sector salud): cada una muestra solo sus campos,
 * en su propio componente diferido, y se emite por su ruta del Api.
 */
@Component({
  selector: 'feat-invoice-issue-page',
  imports: [
    CheckboxComponent,
    ButtonLinkDirective,
    FormField,
    RouterLink,
    TranslocoPipe,
    ButtonComponent,
    CardComponent,
    CardActionsDirective,
    DatePickerComponent,
    FieldComponent,
    InputDirective,
    NonNegativeDirective,
    PageTitleComponent,
    SelectComponent,
    LineFieldsComponent,
    HealthFieldsComponent,
    AiuFieldsComponent,
    MandateFieldsComponent,
    TransportFieldsComponent,
    ExportFieldsComponent,
    SearchPickerComponent,
    TotalsPanelComponent,
    PdfPreviewComponent,
  ],
  providers: [provideDocumentsI18n(), DocumentActions, VariantFieldsStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './invoice-issue.page.html',
  styleUrls: ['./documents-page.css', './invoice-issue.page.css'],
})
export class InvoiceIssuePage implements HasUnsavedChanges {
  private readonly api = inject(Api);
  private readonly router = inject(Router);
  private readonly toasts = inject(ToastStore);
  private readonly transloco = inject(TranslocoService);
  private readonly actions = inject(DocumentActions);
  private readonly planFamilies = inject(PlanFamiliesStore);
  /**
   * Data of the AIU, mandate, transport and export variants; their rules live in their deferred cards, which attach
   * their form here while shown (`active`).
   */
  private readonly variantData = inject(VariantFieldsStore);

  /** Una llave por formulario abierto: un reintento del mismo envío devuelve el mismo documento. */
  private readonly idempotencyKey = crypto.randomUUID();

  protected readonly invoiceForm = createInvoiceForm();
  /** «Sector salud» section: off by default; its rules only apply once the person turns it on. */
  protected readonly healthForm = createHealthForm();

  /** «Tipo de factura»: the variant decides which fields show and which Api route issues it. */
  protected readonly variant = signal<InvoiceVariant>('standard');
  /**
   * The health-sector invoice is a package of its own (phase 7b, S2.1): its option only shows when the current plan
   * includes it. The other variants belong to the invoice package.
   */
  protected readonly variants = computed(() =>
    INVOICE_VARIANTS.filter(
      (id) => id !== 'health' || this.planFamilies.includes('health_invoice'),
    ).map((id) => ({ id, name: this.text(`issue.variant.options.${id}`) })),
  );
  protected readonly variantHint = computed(() =>
    this.text(`issue.variant.hints.${this.variant()}`),
  );
  protected readonly canPreview = computed(() => hasPreview(this.variant()));
  protected readonly paymentForms = computed(() =>
    PAYMENT_FORMS.map((id) => ({ id, name: this.text(`issue.paymentForms.${id}`) })),
  );
  protected readonly paymentMethods = computed(() =>
    PAYMENT_METHODS.map((id) => ({ id, name: this.text(`issue.paymentMethods.${id}`) })),
  );

  protected readonly customer = signal<CustomerResponse | null>(null);
  /** Correo del cliente elegido, para explicar a dónde irá la factura (vacío si no tiene). */
  protected readonly customerEmail = computed(() => {
    const email = this.customer()?.email;
    return typeof email === 'string' ? email.trim() : '';
  });
  protected readonly submitting = signal(false);
  protected readonly issueError = signal<{ message: string; details: string[] } | null>(null);
  protected readonly previewing = signal(false);
  /** PDF de la vista previa abierto en el diálogo; `null` si está cerrado. */
  protected readonly previewPdf = signal<Blob | null>(null);
  protected readonly previewError = signal<string | null>(null);
  private issued = false;

  protected readonly onCredit = computed(
    () => this.invoiceForm.paymentFormId().value() === CREDIT_PAYMENT_FORM,
  );
  protected readonly lineCount = computed(() => this.invoiceForm.lines().value().length);
  /** Descriptions of the lines, for the variant cards (titles of the per-line fields, the AIU administration line). */
  protected readonly lineNames = computed(() =>
    this.invoiceForm
      .lines()
      .value()
      .map((line) => line.description),
  );

  // Búsquedas de clientes y productos en el Api (nunca se descarga la lista completa).
  private readonly customerTerm = signal('');
  private readonly productTerm = signal('');
  protected readonly customerSearch = debouncedSearch(this.customerTerm, (term) =>
    this.api
      .invoke(listCustomers, { search: term, limit: SEARCH_LIMIT }, silent())
      .pipe(map((page) => page.items ?? [])),
  );
  protected readonly productSearch = debouncedSearch(this.productTerm, (term) =>
    this.api
      .invoke(listProducts, { search: term, limit: SEARCH_LIMIT }, silent())
      .pipe(map((page) => page.items ?? [])),
  );

  protected readonly customerOptions = computed<PickerOption[]>(() =>
    this.customerSearch().items.map((item) => ({
      id: item.id ?? '',
      title: item.name ?? '',
      detail: [item.identification_number, item.email].filter(Boolean).join(' · '),
    })),
  );
  protected readonly productOptions = computed<PickerOption[]>(() =>
    this.productSearch().items.map((item) => ({
      id: item.id ?? '',
      title: item.name ?? '',
      detail: item.code ?? '',
    })),
  );
  protected readonly customerLabels: PickerLabels = this.pickerLabels('customer');
  protected readonly productLabels: PickerLabels = this.pickerLabels('product');

  /** Totales e impuestos del servidor para las líneas de este momento. */
  protected readonly totals = serverTotals(
    computed(() => buildCalculationRequest(this.invoiceForm().value())),
  );
  protected readonly calculated = this.totals.calculated;
  /**
   * The totals the invoice will carry: the server's, with the user's contribution of the health section taken off the
   * payable amount (`contributionTotals`, DIAN rule FAU14); `null` while the contribution exceeds it.
   */
  protected readonly issueTotals = computed(() => {
    const totals = this.calculated()?.legal_monetary_totals;
    return totals ? contributionTotals(totals, this.healthForm().value()) : undefined;
  });
  protected readonly contributionTooHigh = computed(() => this.issueTotals() === null);

  protected readonly canIssue = computed(
    () =>
      !this.submitting() &&
      this.customer() !== null &&
      this.calculated() !== null &&
      !this.contributionTooHigh() &&
      this.invoiceForm().valid() &&
      this.variantValid(),
  );

  /**
   * Only the chosen variant's fields count: the health section (its rules are off unless chosen) or the form the
   * variant card attached, which must be on screen.
   */
  private readonly variantValid = computed(() => {
    if (!this.cardVariant()) {
      return this.healthForm().valid();
    }
    return this.variantData.active()?.valid() ?? false;
  });

  /** Whether the chosen variant keeps its fields in a card of its own (AIU, mandate, transport, export). */
  private readonly cardVariant = computed(
    () => this.variant() !== 'standard' && this.variant() !== 'health',
  );

  hasUnsavedChanges(): boolean {
    return (
      !this.issued &&
      (this.invoiceForm().dirty() ||
        this.healthForm().dirty() ||
        this.variantData.active()?.dirty() === true ||
        this.variant() !== 'standard' ||
        this.customer() !== null)
    );
  }

  /** Changes the invoice type; the health section's rules apply only while it is the chosen one. */
  protected chooseVariant(value: string): void {
    if (!isInvoiceVariant(value)) return;
    this.variant.set(value);
    this.healthForm.enabled().value.set(value === 'health');
    this.issueError.set(null);
    this.previewError.set(null);
  }

  protected searchCustomers(term: string): void {
    this.customerTerm.set(term);
  }

  protected chooseCustomer(id: string): void {
    this.customer.set(this.customerSearch().items.find((item) => item.id === id) ?? null);
    this.customerTerm.set('');
  }

  protected clearCustomer(): void {
    this.customer.set(null);
  }

  protected searchProducts(term: string): void {
    this.productTerm.set(term);
  }

  protected addProduct(id: string): void {
    const product = this.productSearch().items.find((item) => item.id === id);
    if (product) {
      this.addLines([lineFromProduct(product)]);
      this.productTerm.set('');
    }
  }

  protected addFreeLine(): void {
    this.addLines([emptyLine()]);
  }

  /** Lines at the end of the invoice (the AIU card adds administration, contingencies and profit). */
  protected addLines(added: InvoiceLineModel[]): void {
    this.invoiceForm.lines().value.update((lines) => [...lines, ...added]);
  }

  /** Removes the line and its per-line data in the variants, so the indexes stay aligned. */
  protected removeLine(index: number): void {
    this.invoiceForm.lines().value.update((lines) => lines.filter((_, i) => i !== index));
    this.variantData.removeLine(index);
  }

  /** Campos de la línea `index` (siempre existe: la plantilla recorre las líneas del modelo). */
  protected lineFields(index: number) {
    return this.invoiceForm.lines[index] as NonNullable<(typeof this.invoiceForm.lines)[number]>;
  }

  /** Valor de la línea que calculó el servidor, si el cálculo está al día. */
  protected lineAmount(index: number): number | string | undefined {
    return this.calculated()?.lines[index]?.line_extension_amount;
  }

  protected fieldError(field: 'paymentDueDate' | 'durationDays'): string | null {
    const state = this.invoiceForm[field]();
    if (!state.touched() || state.errors().length === 0) {
      return null;
    }
    return this.text(
      field === 'paymentDueDate' ? 'issue.dueDateRequired' : 'issue.durationRequired',
    );
  }

  protected async issue(event: Event): Promise<void> {
    event.preventDefault();
    const customer = this.customer();
    const calculated = this.calculated();
    if (!this.canIssue() || !customer || !calculated) {
      return;
    }
    this.submitting.set(true);
    this.issueError.set(null);
    const send = (place: (errors: FieldErrors) => PlacedServerErrors) => () =>
      this.send(customer, calculated, place);
    try {
      // `submit` places the Api's errors of the chosen variant on its fields until the person changes them.
      const card = this.cardVariant() ? this.variantData.active() : null;
      if (card) {
        await card.submit((place) => this.send(customer, calculated, place));
      } else {
        await submit(this.healthForm, {
          action: send((errors) => healthServerErrors(this.healthForm, errors)),
        });
      }
    } finally {
      this.submitting.set(false);
    }
  }

  /**
   * Issues the invoice on the route of its variant; on a 422 it returns the errors `place` puts on the variant's fields
   * and lists the others.
   */
  private async send(
    customer: CustomerResponse,
    calculated: DocumentTotalsCalculation,
    place: (errors: FieldErrors) => PlacedServerErrors,
  ): Promise<ValidationError.WithFieldTree[] | undefined> {
    try {
      const body = this.body(customer, calculated);
      const response = await firstValueFrom(
        this.api.invoke(
          issueOperationOf(this.variant()),
          { body },
          new HttpContext().set(IDEMPOTENCY_KEY, this.idempotencyKey),
        ),
      );
      this.issued = true;
      this.toasts.show({
        kind: 'success',
        text: this.text('issue.issued', { number: response.document.full_number ?? '' }),
      });
      await this.router.navigate(['/documentos', response.document.id]);
      return undefined;
    } catch (error) {
      // Los errores sin detalle por campo ya los avisa core; los de validación se muestran aquí.
      if (!(error instanceof AppError) || !error.hasFieldErrors) {
        return undefined;
      }
      const variant = place(error.fieldErrors);
      this.issueError.set({
        message: error.message,
        details: Object.entries(error.fieldErrors)
          .filter(([key]) => !variant.placed.includes(key))
          .flatMap(([, messages]) => messages),
      });
      return variant.errors;
    }
  }

  /** The body of the national invoice with the fields of the chosen variant. */
  private body(customer: CustomerResponse, calculated: DocumentTotalsCalculation) {
    const body = buildInvoiceBody(
      this.invoiceForm().value(),
      customer,
      calculated,
      this.healthForm().value(),
    );
    const card = this.cardVariant() ? this.variantData.active() : null;
    return card ? card.apply(body) : body;
  }

  protected savePreview(): void {
    const pdf = this.previewPdf();
    if (pdf) this.actions.savePreview(pdf);
  }

  /** Abre el PDF que tendría la factura (sin emitirla); un 503 es el conversor de PDF caído. */
  protected async preview(): Promise<void> {
    const customer = this.customer();
    const calculated = this.calculated();
    if (!this.canIssue() || !this.canPreview() || this.previewing() || !customer || !calculated) {
      return;
    }
    this.previewing.set(true);
    this.previewError.set(null);
    this.issueError.set(null);
    const result = await this.actions.fetchPreview(
      previewInvoice.PATH,
      this.body(customer, calculated),
    );
    this.previewing.set(false);
    if (result.ok) {
      this.previewPdf.set(result.pdf);
      return;
    }
    const problem = previewProblem(result.error);
    this.issueError.set(problem.validation);
    this.previewError.set(
      problem.notice &&
        ('key' in problem.notice ? this.text(problem.notice.key) : problem.notice.message),
    );
  }

  private pickerLabels(kind: 'customer' | 'product'): PickerLabels {
    return {
      search: this.text(`issue.${kind}Search`),
      hint: this.text(`issue.${kind}SearchHint`),
      placeholder: this.text(`issue.${kind}SearchPlaceholder`),
      results: this.text(`issue.${kind}Results`),
      none: this.text(`issue.${kind}None`),
      searching: this.text('issue.searching'),
      error: this.text('issue.searchError'),
      choose: this.text(`issue.${kind}Choose`),
    };
  }

  private text(key: string, params?: Record<string, string>): string {
    return this.transloco.translate(`${DOCUMENTS_I18N_SCOPE}.${key}`, params);
  }
}
