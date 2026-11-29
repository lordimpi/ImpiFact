import { DOCUMENT } from '@angular/common';
import { HttpClient, HttpContext, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { ApiConfiguration } from '../api-shell';
import { firstValueFrom } from 'rxjs';
import { SKIP_ERROR_TOAST } from '../http/api-request';

/** File name of `Content-Disposition` (also the RFC 5987 `filename*` form), or `fallback` when it has none. */
export function fileNameFrom(response: HttpResponse<unknown>, fallback: string): string {
  const header = response.headers.get('Content-Disposition') ?? '';
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(header)?.[1];
  if (encoded) {
    try {
      return decodeURIComponent(encoded);
    } catch {
      // A badly encoded name does not stop the download: the plain name or the fallback is used.
    }
  }
  return /filename="?([^";]+)"?/i.exec(header)?.[1] ?? fallback;
}

/**
 * Downloads a file of the Api with the session's token. The access token lives only in memory, so the file is asked
 * with HttpClient (the interceptors add the Bearer) and saved from a `Blob`, never through a plain link to the Api. Core
 * does not show a toast for its errors: the caller explains them. An Api error arrives as `AppError` (the interceptor
 * reads the problem from the blob body).
 */
@Injectable({ providedIn: 'root' })
export class FileDownloads {
  private readonly http = inject(HttpClient);
  private readonly config = inject(ApiConfiguration);
  private readonly document = inject(DOCUMENT);

  /**
   * Asks `path` (relative to the Api root, for example `/api/v1/backups/{id}/download`) and saves it under the name
   * the Api gives, or `fallbackName`.
   * @returns The name the file was saved with.
   */
  async download(path: string, fallbackName: string): Promise<string> {
    const response = await firstValueFrom(
      this.http.get(`${this.config.rootUrl}${path}`, {
        responseType: 'blob',
        observe: 'response',
        context: new HttpContext().set(SKIP_ERROR_TOAST, true),
      }),
    );
    const name = fileNameFrom(response, fallbackName);
    this.save(response.body ?? new Blob([]), name);
    return name;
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
