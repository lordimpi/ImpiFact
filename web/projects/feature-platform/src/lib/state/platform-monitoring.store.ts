import { DOCUMENT } from '@angular/common';
import { HttpContext } from '@angular/common/http';
import { inject } from '@angular/core';
import { Api, PlatformMonitoringResponse, getPlatformMonitoring } from '@impifact/api';
import { SKIP_ERROR_TOAST } from '@impifact/core';
import {
  patchState,
  signalStore,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { firstValueFrom } from 'rxjs';

/** Cada cuánto se vuelve a pedir el monitoreo, como la campana de avisos. */
export const MONITORING_POLL_MS = 60_000;

interface PlatformMonitoringState {
  /** La última respuesta buena; se sigue mostrando si falla una actualización. */
  data: PlatformMonitoringResponse | null;
  /** `loading` hasta la primera respuesta, `ready` con datos y `error` si la primera consulta falló. */
  status: 'loading' | 'ready' | 'error';
  /** Si falló la última actualización (con datos anteriores en pantalla). */
  stale: boolean;
}

/**
 * Monitoreo de la plataforma (NgRx SignalStore) para `/plataforma/monitoreo`: pide `getPlatformMonitoring` al abrir la
 * página y después cada 60 s, sin botón para recargar. Se pausa con la pestaña oculta (al volver consulta enseguida) y
 * se detiene al salir de la página. Un error no borra los datos que ya estaban: los marca como desactualizados y se
 * vuelve a intentar en el siguiente ciclo. Se provee en la página.
 */
export const PlatformMonitoringStore = signalStore(
  withState<PlatformMonitoringState>({ data: null, status: 'loading', stale: false }),
  withProps(() => ({ _api: inject(Api), _document: inject(DOCUMENT) })),
  withMethods((store) => {
    let timer: ReturnType<typeof setTimeout> | null = null;
    let active = false;
    /** Sube al detener el store: una respuesta que llega después se descarta. */
    let generation = 0;

    const hidden = () => store._document.visibilityState === 'hidden';

    function clearTimer(): void {
      if (timer !== null) {
        clearTimeout(timer);
        timer = null;
      }
    }

    function schedule(): void {
      clearTimer();
      if (active && !hidden()) {
        timer = setTimeout(() => {
          timer = null;
          void refresh().finally(schedule);
        }, MONITORING_POLL_MS);
      }
    }

    async function refresh(): Promise<void> {
      if (!active) {
        return;
      }
      const asked = generation;
      try {
        const data = await firstValueFrom(
          store._api.invoke(
            getPlatformMonitoring,
            undefined,
            new HttpContext().set(SKIP_ERROR_TOAST, true),
          ),
        );
        if (asked === generation) {
          patchState(store, { data, status: 'ready', stale: false });
        }
      } catch {
        if (asked === generation) {
          patchState(store, store.data() ? { stale: true } : { status: 'error' });
        }
      }
    }

    function onVisibility(): void {
      if (!active) {
        return;
      }
      if (hidden()) {
        clearTimer();
      } else {
        void refresh();
        schedule();
      }
    }

    return {
      /** Primera consulta y ciclo de 60 s. */
      start(): void {
        if (active) {
          return;
        }
        active = true;
        store._document.addEventListener('visibilitychange', onVisibility);
        if (!hidden()) {
          void refresh();
        }
        schedule();
      },
      stop(): void {
        generation++;
        active = false;
        clearTimer();
        store._document.removeEventListener('visibilitychange', onVisibility);
      },
    };
  }),
  withHooks({
    onDestroy(store) {
      store.stop();
    },
  }),
);
