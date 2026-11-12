import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { RegistrationApi, toProblem } from './registration-api';
import { TokenStore, authInterceptor } from '../auth/auth';

function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
  });
  return { api: TestBed.inject(RegistrationApi), http: TestBed.inject(HttpTestingController), tokens: TestBed.inject(TokenStore) };
}

describe('RegistrationApi', () => {
  it('posts a registration with the Idempotency-Key header', async () => {
    const { api, http } = setup();
    const pending = api.register(
      { patient: { title: 'Mr', firstName: 'T', lastName: 'P', gender: 'Male', identifiers: [] }, visit: {}, services: [], payment: { mode: 'Cash', amount: 0 } },
      'key-123',
    );
    const request = http.expectOne('/api/v1/registrations');
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('Idempotency-Key')).toBe('key-123');
    request.flush({ subjectEncounterNo: 1 });
    await pending;
    http.verify();
  });

  it('searches services with the search text as a query parameter', async () => {
    const { api, http } = setup();
    const pending = api.searchServices('syn');
    const request = http.expectOne((r) => r.url === '/api/v1/services' && r.params.get('search') === 'syn');
    request.flush([]);
    await pending;
  });

  it('adds the bearer token to API calls only', async () => {
    const { api, http, tokens } = setup();
    tokens.set('synthetic-token');
    const pending = api.searchServices('syn');
    const request = http.expectOne((r) => r.url === '/api/v1/services');
    expect(request.request.headers.get('Authorization')).toBe('Bearer synthetic-token');
    request.flush([]);
    await pending;
  });

  it('sends no Authorization header when nobody is signed in', async () => {
    const { api, http } = setup();
    const pending = api.searchServices('syn');
    const request = http.expectOne((r) => r.url === '/api/v1/services');
    expect(request.request.headers.has('Authorization')).toBe(false);
    request.flush([]);
    await pending;
  });
});

describe('toProblem', () => {
  it('reads code, title, correlation id and field errors from a problem response', () => {
    const problem = toProblem(
      new HttpErrorResponse({
        status: 422,
        error: { code: 'validation-failed', title: 'bad', correlationId: 'c1', errors: { 'patient.title': ['required'] } },
      }),
    );
    expect(problem).toMatchObject({ status: 422, code: 'validation-failed', correlationId: 'c1', retryable: false });
    expect(problem.fieldErrors['patient.title']).toEqual(['required']);
  });

  it('marks network failures and server faults as retryable, definite refusals as not', () => {
    expect(toProblem(new HttpErrorResponse({ status: 0 })).retryable).toBe(true);
    expect(toProblem(new HttpErrorResponse({ status: 503 })).retryable).toBe(true);
    expect(toProblem(new HttpErrorResponse({ status: 500 })).retryable).toBe(true);
    for (const status of [400, 403, 409, 422]) expect(toProblem(new HttpErrorResponse({ status })).retryable).toBe(false);
  });

  it('handles unknown errors safely', () => {
    expect(toProblem(new Error('boom')).code).toBe('unexpected');
  });
});
