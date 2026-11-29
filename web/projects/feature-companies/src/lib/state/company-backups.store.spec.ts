import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Injector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SKIP_ERROR_TOAST } from '@impifact/core';
import { BACKUPS_POLL_MS, CompanyBackupsStore } from './company-backups.store';

const LIST = '/api/v1/backups';
const SCHEDULE = '/api/v1/backups/schedule';

const pendingBackup = {
  id: 'b1',
  status: 'pending',
  kind: 'manual',
  created_at: '2026-11-29T13:00:00Z',
};
const readyBackup = { ...pendingBackup, status: 'ready', size_bytes: 2048 };

function setVisibility(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
  document.dispatchEvent(new Event('visibilitychange'));
}

describe('CompanyBackupsStore', () => {
  let http: HttpTestingController;

  const lists = () => http.match((request) => request.method === 'GET' && request.url === LIST);
  const settle = () => vi.advanceTimersByTimeAsync(0);

  function setUp() {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), CompanyBackupsStore],
    });
    http = TestBed.inject(HttpTestingController);
    return TestBed.inject(Injector).get(CompanyBackupsStore);
  }

  async function started(list: object) {
    const store = setUp();
    const start = store.start();
    const first = lists();
    expect(first).toHaveLength(1);
    expect(first[0]!.request.context.get(SKIP_ERROR_TOAST)).toBe(true);
    first[0]!.flush(list);
    http.expectOne(SCHEDULE).flush({ frequency: 'weekly', next_run_at: '2026-11-30T05:00:00Z' });
    await settle();
    await start;
    return store;
  }

  beforeEach(() => {
    vi.useFakeTimers();
    setVisibility('visible');
  });

  afterEach(() => {
    vi.useRealTimers();
    setVisibility('visible');
  });

  it('reads the list and the schedule and does not poll when nothing is pending', async () => {
    const store = await started({ items: [readyBackup], has_active: false });

    expect(store.status()).toBe('ready');
    expect(store.items()).toEqual([readyBackup]);
    expect(store.schedule()?.frequency).toBe('weekly');
    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS * 3);
    expect(lists()).toHaveLength(0);
  });

  it('polls every 5 seconds while a backup is pending and stops once it is ready', async () => {
    const store = await started({ items: [pendingBackup], has_active: true });

    vi.advanceTimersByTime(BACKUPS_POLL_MS - 1);
    expect(lists()).toHaveLength(0);
    vi.advanceTimersByTime(1);
    lists()[0]!.flush({ items: [{ ...pendingBackup, status: 'processing' }], has_active: true });
    await settle();
    expect(store.items()[0]!.status).toBe('processing');

    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS);
    lists()[0]!.flush({ items: [readyBackup], has_active: false });
    await settle();
    expect(store.items()[0]!.status).toBe('ready');
    expect(store.hasActive()).toBe(false);

    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS * 3);
    expect(lists()).toHaveLength(0);
  });

  it('pauses the polling while the tab is hidden and asks at once when it comes back', async () => {
    await started({ items: [pendingBackup], has_active: true });

    setVisibility('hidden');
    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS * 2);
    expect(lists()).toHaveLength(0);

    setVisibility('visible');
    expect(lists()).toHaveLength(1);
  });

  it('requests a backup, puts it first and starts polling', async () => {
    const store = await started({ items: [readyBackup], has_active: false });

    const request = store.request();
    const post = http.expectOne(
      (candidate) => candidate.method === 'POST' && candidate.url === LIST,
    );
    post.flush({ ...pendingBackup, id: 'b2' }, { status: 202, statusText: 'Accepted' });
    await request;

    expect(store.items().map((item) => item.id)).toEqual(['b2', 'b1']);
    expect(store.hasActive()).toBe(true);
    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS);
    expect(lists()).toHaveLength(1);
  });

  it('saves the frequency with PUT', async () => {
    const store = await started({ items: [], has_active: false });

    const saving = store.setFrequency('monthly');
    const put = http.expectOne(
      (candidate) => candidate.method === 'PUT' && candidate.url === SCHEDULE,
    );
    expect(put.request.body).toEqual({ frequency: 'monthly' });
    put.flush({ frequency: 'monthly', next_run_at: '2026-11-30T05:00:00Z' });
    await saving;

    expect(store.schedule()?.frequency).toBe('monthly');
  });

  it('stops polling when the page closes', async () => {
    const store = await started({ items: [pendingBackup], has_active: true });

    store.stop();
    await vi.advanceTimersByTimeAsync(BACKUPS_POLL_MS * 2);
    expect(lists()).toHaveLength(0);
  });
});
