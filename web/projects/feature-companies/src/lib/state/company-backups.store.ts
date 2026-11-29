import { DOCUMENT } from '@angular/common';
import { HttpContext } from '@angular/common/http';
import { inject } from '@angular/core';
import {
  Api,
  BackupResponse,
  BackupScheduleResponse,
  downloadCompanyBackup,
  getBackupSchedule,
  listCompanyBackups,
  requestCompanyBackup,
  setBackupSchedule,
} from '@impifact/api';
import { FileDownloads, SKIP_ERROR_TOAST } from '@impifact/core';
import {
  patchState,
  signalStore,
  withHooks,
  withMethods,
  withProps,
  withState,
} from '@ngrx/signals';
import { firstValueFrom } from 'rxjs';

/** How often the list is asked again while a backup is pending or in progress. */
export const BACKUPS_POLL_MS = 5_000;

/** Frequencies of the schedule, in the order the selector offers them. */
export const BACKUP_FREQUENCIES = ['off', 'weekly', 'monthly'] as const;

export type BackupFrequency = (typeof BACKUP_FREQUENCIES)[number];

interface CompanyBackupsState {
  items: BackupResponse[];
  /** A backup is pending or in progress: no other can be requested and the list keeps refreshing. */
  hasActive: boolean;
  /** `loading` until the first answer, `ready` with data and `error` if the first read failed. */
  status: 'loading' | 'ready' | 'error';
  schedule: BackupScheduleResponse | null;
  requesting: boolean;
  savingSchedule: boolean;
  /** Backup whose file is being downloaded; its button shows a spinner meanwhile. */
  downloadingId: string | null;
}

/** The page shows its own messages for these calls, so core does not open a toast. */
const QUIET = () => new HttpContext().set(SKIP_ERROR_TOAST, true);

/**
 * Backups of the active company (NgRx SignalStore) for `/empresa/respaldos` (phase 7b, T7): the recent list
 * (`listCompanyBackups`) and the schedule (`getBackupSchedule`). While a backup is pending or in progress the list is
 * asked again every 5 s, without a «Recargar» button, and stops once it is ready or failed; it pauses with the tab
 * hidden and stops when the page closes. Requesting, scheduling and downloading throw the Api error (`AppError`) for the
 * page to explain. Provided by the page.
 */
export const CompanyBackupsStore = signalStore(
  withState<CompanyBackupsState>({
    items: [],
    hasActive: false,
    status: 'loading',
    schedule: null,
    requesting: false,
    savingSchedule: false,
    downloadingId: null,
  }),
  withProps(() => ({
    _api: inject(Api),
    _files: inject(FileDownloads),
    _document: inject(DOCUMENT),
  })),
  withMethods((store) => {
    let timer: ReturnType<typeof setTimeout> | null = null;
    let active = false;
    /** Goes up when the store stops: a late answer is dropped. */
    let generation = 0;

    const hidden = () => store._document.visibilityState === 'hidden';

    function clearTimer(): void {
      if (timer !== null) {
        clearTimeout(timer);
        timer = null;
      }
    }

    /** Asks again in 5 s only while something is pending and the tab is visible. */
    function schedulePoll(): void {
      clearTimer();
      if (active && store.hasActive() && !hidden()) {
        timer = setTimeout(() => {
          timer = null;
          void refresh().finally(schedulePoll);
        }, BACKUPS_POLL_MS);
      }
    }

    async function refresh(): Promise<void> {
      if (!active) {
        return;
      }
      const asked = generation;
      try {
        const list = await firstValueFrom(
          store._api.invoke(listCompanyBackups, undefined, QUIET()),
        );
        if (asked === generation) {
          patchState(store, {
            items: list.items ?? [],
            hasActive: list.has_active ?? false,
            status: 'ready',
          });
        }
      } catch {
        if (asked === generation && store.status() === 'loading') {
          patchState(store, { status: 'error' });
        }
      }
    }

    async function loadSchedule(): Promise<void> {
      try {
        const schedule = await firstValueFrom(
          store._api.invoke(getBackupSchedule, undefined, QUIET()),
        );
        patchState(store, { schedule });
      } catch {
        // Without the schedule the page still lists the backups; the selector stays on «Apagado».
      }
    }

    function onVisibility(): void {
      if (!active) {
        return;
      }
      if (hidden()) {
        clearTimer();
      } else if (store.hasActive()) {
        void refresh().finally(schedulePoll);
      }
    }

    return {
      /** First reads, and the polling while a backup is pending. */
      async start(): Promise<void> {
        if (active) {
          return;
        }
        active = true;
        store._document.addEventListener('visibilitychange', onVisibility);
        patchState(store, { status: 'loading' });
        await Promise.all([refresh(), loadSchedule()]);
        schedulePoll();
      },

      stop(): void {
        generation++;
        active = false;
        clearTimer();
        store._document.removeEventListener('visibilitychange', onVisibility);
      },

      /** Tries the first read again after it failed. */
      async retry(): Promise<void> {
        patchState(store, { status: 'loading' });
        await refresh();
        schedulePoll();
      },

      /** Requests a backup; the new pending one goes first and the polling starts. */
      async request(): Promise<BackupResponse> {
        patchState(store, { requesting: true });
        try {
          const backup = await firstValueFrom(
            store._api.invoke(requestCompanyBackup, undefined, QUIET()),
          );
          patchState(store, { items: [backup, ...store.items()], hasActive: true });
          schedulePoll();
          return backup;
        } finally {
          patchState(store, { requesting: false });
        }
      },

      async setFrequency(frequency: BackupFrequency): Promise<BackupScheduleResponse> {
        patchState(store, { savingSchedule: true });
        try {
          const schedule = await firstValueFrom(
            store._api.invoke(setBackupSchedule, { body: { frequency } }, QUIET()),
          );
          patchState(store, { schedule });
          return schedule;
        } finally {
          patchState(store, { savingSchedule: false });
        }
      },

      /** Saves the ZIP with the session's token. */
      async download(backup: BackupResponse): Promise<string> {
        const id = backup.id ?? '';
        patchState(store, { downloadingId: id });
        try {
          return await store._files.download(
            downloadCompanyBackup.PATH.replace('{id}', encodeURIComponent(id)),
            'respaldo.zip',
          );
        } finally {
          patchState(store, { downloadingId: null });
        }
      },
    };
  }),
  withHooks({
    onDestroy(store) {
      store.stop();
    },
  }),
);
