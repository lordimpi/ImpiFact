import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { SKIP_ERROR_TOAST } from '../http/api-request';
import { SessionStore } from '../session/session.store';
import { PlanFamiliesStore, planFamilyGuard } from './plan-families.store';

const SUMMARY = '/api/v1/dashboard/summary';

describe('PlanFamiliesStore', () => {
  let http: HttpTestingController;
  const authenticated = signal(false);
  const companyId = signal<string | null>(null);
  const scopes = signal<string[]>(['documents:read']);

  function setUp() {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        {
          provide: SessionStore,
          useValue: {
            isAuthenticated: authenticated,
            companyId,
            scopes,
            hasScope: (scope: string) => scopes().includes(scope),
            restore: () => Promise.resolve(),
          },
        },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    return TestBed.inject(PlanFamiliesStore);
  }

  function signIn(company = 'company-1') {
    authenticated.set(true);
    companyId.set(company);
    TestBed.tick();
  }

  beforeEach(() => {
    authenticated.set(false);
    companyId.set(null);
    scopes.set(['documents:read']);
  });

  afterEach(() => http.verify());

  it('reads the families of the current plan once per company, without a toast on failure', async () => {
    const store = setUp();
    signIn();

    const request = http.expectOne(SUMMARY);
    expect(request.request.context.get(SKIP_ERROR_TOAST)).toBe(true);
    request.flush({ plan: { families: ['invoice', 'events'] } });
    await store.sync();

    expect(store.includes('invoice')).toBe(true);
    expect(store.includes('events')).toBe(true);
    expect(store.includes('health_invoice')).toBe(false);
    expect(store.includes('support_document')).toBe(false);
    TestBed.tick();
    http.expectNone(SUMMARY);
  });

  it('includes every family without a plan, while loading and after an error', async () => {
    const store = setUp();
    signIn();
    expect(store.includes('health_invoice')).toBe(true);
    http.expectOne(SUMMARY).flush({ plan: null });
    await store.sync();
    expect(store.includes('health_invoice')).toBe(true);

    companyId.set('company-2');
    TestBed.tick();
    http.expectOne(SUMMARY).flush({}, { status: 500, statusText: 'Error' });
    await store.sync();
    expect(store.includes('support_document')).toBe(true);
  });

  it('asks again for another company and forgets the families when the session ends', async () => {
    const store = setUp();
    signIn('company-1');
    http.expectOne(SUMMARY).flush({ plan: { families: ['invoice'] } });
    await store.sync();

    companyId.set('company-2');
    TestBed.tick();
    http.expectOne(SUMMARY).flush({ plan: { families: ['health_invoice'] } });
    await store.sync();
    expect(store.includes('health_invoice')).toBe(true);
    expect(store.includes('invoice')).toBe(false);

    authenticated.set(false);
    TestBed.tick();
    expect(store.families()).toBeNull();
  });

  it('does not ask without an active company or without documents:read', () => {
    setUp();
    authenticated.set(true);
    TestBed.tick();
    scopes.set([]);
    companyId.set('company-1');
    TestBed.tick();

    http.expectNone(SUMMARY);
  });

  it('guards a screen: home when the plan does not include the family, through otherwise', async () => {
    setUp();
    signIn();
    http.expectOne(SUMMARY).flush({ plan: { families: ['invoice'] } });

    const blocked = await TestBed.runInInjectionContext(() =>
      planFamilyGuard('support_document')({} as never, {} as never),
    );
    const allowed = await TestBed.runInInjectionContext(() =>
      planFamilyGuard('invoice')({} as never, {} as never),
    );

    expect(TestBed.inject(Router).serializeUrl(blocked as never)).toBe('/');
    expect(allowed).toBe(true);
  });
});
