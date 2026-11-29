import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpContext, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import {
  ApiConfiguration,
  exportPlatformCompaniesCsv,
  exportPlatformCompaniesXlsx,
} from '@impifact/api';
import { AppError, SKIP_ERROR_TOAST, ToastStore } from '@impifact/core';
import { TranslocoService } from '@jsverse/transloco';
import { firstValueFrom } from 'rxjs';
import { platformText } from '../platform-i18n';
import { CompanyFilters, companyExportParams } from './company-filters';

/**
 * Route and fallback file name of each export format, in the order the «Exportar» menu offers them. Both take the
 * search and the alert filter of the list. A new format is one more line here (plus its `export.formats` and
 * `export.done` texts).
 */
const EXPORTS = {
  csv: { path: exportPlatformCompaniesCsv.PATH, fileName: 'empresas.csv' },
  xlsx: { path: exportPlatformCompaniesXlsx.PATH, fileName: 'empresas.xlsx' },
} as const satisfies Record<string, { path: string; fileName: string }>;

export type CompanyExportFormat = keyof typeof EXPORTS;

export const COMPANY_EXPORT_FORMATS = Object.keys(EXPORTS) as CompanyExportFormat[];

/** File name of `Content-Disposition`; the Api lets the browser read it only when CORS exposes it. */
function fileNameFrom(response: HttpResponse<unknown>, fallback: string): string {
  const header = response.headers.get('Content-Disposition') ?? '';
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header)?.[1];
  if (encoded) {
    try {
      return decodeURIComponent(encoded);
    } catch {
      // A badly encoded name does not stop the download: the fallback is used.
    }
  }
  return /filename="?([^";]+)"?/i.exec(header)?.[1] ?? fallback;
}

/**
 * Exports the companies of the platform with the filters of the list. The access token lives only in memory, so the
 * file is requested with HttpClient (the interceptors add the Bearer) and saved from a `Blob`, never through a plain
 * link to the Api. The generated `exportPlatformCompaniesCsv` and `exportPlatformCompaniesXlsx` drop the body, so only
 * their routes are used. Over 50,000 rows the Api answers 422 `company.export_too_large`; that message, like any other
 * error of the Api, is shown in a toast.
 */
@Injectable()
export class CompanyExports {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly toasts = inject(ToastStore);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  /** Downloads the file and says so; returns whether it was saved. */
  async export(format: CompanyExportFormat, filters: CompanyFilters): Promise<boolean> {
    const target = EXPORTS[format];
    try {
      const response = await firstValueFrom(
        this.http.get(`${this.config.rootUrl}${target.path}`, {
          params: companyExportParams(filters),
          responseType: 'blob',
          observe: 'response',
          context: new HttpContext().set(SKIP_ERROR_TOAST, true),
        }),
      );
      this.save(response.body ?? new Blob([]), fileNameFrom(response, target.fileName));
      this.toasts.show({
        kind: 'success',
        text: platformText(this.transloco, `export.done.${format}`),
      });
      return true;
    } catch (error) {
      this.toasts.show({
        kind: 'error',
        text:
          error instanceof AppError && error.message
            ? error.message
            : platformText(this.transloco, 'export.failed'),
        correlationId: error instanceof AppError ? error.correlationId : null,
      });
      return false;
    }
  }

  private save(blob: Blob, fileName: string): void {
    const url = URL.createObjectURL(blob);
    const link = this.document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.rel = 'noopener';
    this.document.body.appendChild(link);
    link.click();
    link.remove();
    // Released after the click, once the browser took the file.
    setTimeout(() => URL.revokeObjectURL(url));
  }
}
