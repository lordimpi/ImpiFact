import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Injector } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SKIP_ERROR_TOAST } from '@impifact/core';
import { MONITORING_POLL_MS, PlatformMonitoringStore } from './platform-monitoring.store';

const URL = '/api/v1/platform/monitoring';

const snapshot = (generatedAt: string) => ({
  generated_at: generatedAt,
  dian: { status: 'ok', window_minutes: 60, calls: 3, communication_failures: 0 },
  queue: {},
  recent_errors: [],
});

function setVisibility(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
  document.dispatchEvent(new Event('visibilitychange'));
}

describe('PlatformMonitoringStore', () => {
  let http: HttpTestingController;
  let injector: Injector;

  const pending = () => http.match((request) => request.url === URL);
  /** Deja correr las promesas pendientes (la respuesta llega al store en una microtarea). */
  const settle = () => vi.advanceTimersByTimeAsync(0);

  function setUp() {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), PlatformMonitoringStore],
    });
    http = TestBed.inject(HttpTestingController);
    injector = TestBed.inject(Injector);
    return injector.get(PlatformMonitoringStore);
  }

  beforeEach(() => {
    vi.useFakeTimers();
    setVisibility('visible');
  });

  afterEach(() => {
    vi.useRealTimers();
    setVisibility('visible');
  });

  it('asks once on start and then every 60 seconds, without showing an error toast', async () => {
    const store = setUp();
    store.start();

    const first = pending();
    expect(first).toHaveLength(1);
    expect(first[0]!.request.context.get(SKIP_ERROR_TOAST)).toBe(true);
    first[0]!.flush(snapshot('2026-11-28T15:00:00Z'));
    await settle();
    expect(store.status()).toBe('ready');
    expect(store.data()?.generated_at).toBe('2026-11-28T15:00:00Z');

    vi.advanceTimersByTime(MONITORING_POLL_MS - 1);
    expect(pending()).toHaveLength(0);
    vi.advanceTimersByTime(1);
    const second = pending();
    expect(second).toHaveLength(1);
    second[0]!.flush(snapshot('2026-11-28T15:01:00Z'));
    await settle();
    expect(store.data()?.generated_at).toBe('2026-11-28T15:01:00Z');

    await vi.advanceTimersByTimeAsync(MONITORING_POLL_MS);
    expect(pending()).toHaveLength(1);
  });

  it('shows the error state when the first answer fails and recovers on the next cycle', async () => {
    const store = setUp();
    store.start();

    pending()[0]!.flush(null, { status: 503, statusText: 'Service Unavailable' });
    await settle();
    expect(store.status()).toBe('error');
    expect(store.data()).toBeNull();

    await vi.advanceTimersByTimeAsync(MONITORING_POLL_MS);
    pending()[0]!.flush(snapshot('2026-11-28T15:01:00Z'));
    await settle();
    expect(store.status()).toBe('ready');
  });

  it('keeps the last data and marks it stale when a refresh fails', async () => {
    const store = setUp();
    store.start();
    pending()[0]!.flush(snapshot('2026-11-28T15:00:00Z'));
    await settle();

    await vi.advanceTimersByTimeAsync(MONITORING_POLL_MS);
    pending()[0]!.flush(null, { status: 500, statusText: 'Error' });
    await settle();

    expect(store.status()).toBe('ready');
    expect(store.stale()).toBe(true);
    expect(store.data()?.generated_at).toBe('2026-11-28T15:00:00Z');

    await vi.advanceTimersByTimeAsync(MONITORING_POLL_MS);
    pending()[0]!.flush(snapshot('2026-11-28T15:02:00Z'));
    await settle();
    expect(store.stale()).toBe(false);
  });

  it('pauses while the tab is hidden and asks right away when it is shown again', async () => {
    const store = setUp();
    store.start();
    pending()[0]!.flush(snapshot('2026-11-28T15:00:00Z'));
    await settle();

    setVisibility('hidden');
    vi.advanceTimersByTime(MONITORING_POLL_MS * 3);
    expect(pending()).toHaveLength(0);

    setVisibility('visible');
    expect(pending()).toHaveLength(1);
  });

  it('stops asking when the page goes away and ignores a late answer', async () => {
    const store = setUp();
    store.start();
    const late = pending()[0]!;

    store.stop();
    late.flush(snapshot('2026-11-28T15:00:00Z'));
    await settle();
    vi.advanceTimersByTime(MONITORING_POLL_MS * 2);

    expect(pending()).toHaveLength(0);
    expect(store.data()).toBeNull();
  });
});
