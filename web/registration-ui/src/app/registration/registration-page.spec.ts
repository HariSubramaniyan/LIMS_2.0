import { TestBed } from '@angular/core/testing';
import { HttpErrorResponse } from '@angular/common/http';
import {
  PricePreview,
  RegisterRequest,
  RegistrationApi,
  RegistrationResult,
  ServiceSearchItem,
} from '../api/registration-api';
import { RegistrationPage } from './registration-page';

// Synthetic data only. The API is replaced by a mock: these tests cover the page's behaviour, not the server.

const SERVICE: ServiceSearchItem = { serviceType: 'ANA', serviceNo: 7, serviceCode: 'SYNA1', serviceName: 'Synthetic Analyte' };
const PREVIEW: PricePreview = {
  lines: [{ serviceNo: 7, serviceType: 'ANA', serviceCode: 'SYNA1', serviceName: 'Synthetic Analyte', rate: 100, discount: 10, net: 90 }],
  gross: 100,
  discount: 10,
  net: 90,
};
const RESULT: RegistrationResult = {
  subjectEncounterNo: 5,
  subjectId: 'SP000001',
  encounterId: 'SV000001',
  billNo: 'SB000001',
  netAmount: 90,
  paidAmount: 90,
  dueAmount: 0,
  barcodeStatus: 'NotRequested',
};

class MockApi {
  registerCalls: { request: RegisterRequest; key: string }[] = [];
  registerOutcomes: (RegistrationResult | HttpErrorResponse)[] = [];
  duplicateOutcome = 0;
  searches: string[] = [];

  async register(request: RegisterRequest, key: string): Promise<RegistrationResult> {
    this.registerCalls.push({ request, key });
    const next = this.registerOutcomes.shift() ?? RESULT;
    if (next instanceof HttpErrorResponse) throw next;
    return next;
  }
  async searchServices(text: string): Promise<ServiceSearchItem[]> {
    this.searches.push(text);
    return [SERVICE];
  }
  async previewPrice(): Promise<PricePreview> {
    return PREVIEW;
  }
  async checkDuplicate(): Promise<{ outcome: number; meaning: string }> {
    return { outcome: this.duplicateOutcome, meaning: '' };
  }
}

type PageInternals = {
  addService(item: ServiceSearchItem): Promise<void>;
  submit(): Promise<void>;
  checkDuplicate(): Promise<void>;
  newRegistration(): void;
  canSubmit(): boolean;
  problem(): { code: string; retryable: boolean } | null;
  result(): RegistrationResult | null;
  duplicateMessage(): string | null;
  due(): number;
};

async function setup(api = new MockApi()) {
  await TestBed.configureTestingModule({
    imports: [RegistrationPage],
    providers: [{ provide: RegistrationApi, useValue: api }],
  }).compileComponents();
  const fixture = TestBed.createComponent(RegistrationPage);
  const page = fixture.componentInstance as unknown as PageInternals;
  const form = (fixture.componentInstance as unknown as { form: import('@angular/forms').FormGroup }).form;
  await fixture.whenStable();
  return { fixture, page, form, api };
}

function fillPatient(form: import('@angular/forms').FormGroup): void {
  form.patchValue({
    title: 'Mr', firstName: 'Test', lastName: 'Patient', gender: 'Male', dob: '1990-01-01',
    identifierType: 'SYN', identifierValue: 'SYN-0001',
  });
}

function http(status: number, body: object = {}): HttpErrorResponse {
  return new HttpErrorResponse({ status, error: body });
}

describe('RegistrationPage', () => {
  it('cannot submit before a service is chosen and priced', async () => {
    const { page, form } = await setup();
    fillPatient(form);
    expect(page.canSubmit()).toBe(false);
  });

  it('adds a service, shows the server price and defaults the payment to the net amount', async () => {
    const { page, form } = await setup();
    await page.addService(SERVICE);
    expect(form.value.paymentAmount).toBe(90);
    expect(page.canSubmit()).toBe(true);
  });

  it('recomputes the due amount as the amount received changes', async () => {
    const { page, form } = await setup();
    await page.addService(SERVICE);
    expect(page.due()).toBe(0);
    form.patchValue({ paymentAmount: 40 });
    expect(page.due()).toBe(50);
    form.patchValue({ paymentAmount: 90 });
    expect(page.due()).toBe(0);
  });

  it('does not submit an invalid form and marks the fields as touched', async () => {
    const { page, form, api } = await setup();
    await page.addService(SERVICE);
    await page.submit();
    expect(api.registerCalls.length).toBe(0);
    expect(form.touched).toBe(true);
  });

  it('sends only contract fields: no tenant, branch, user, totals, IDs or prices', async () => {
    const { page, form, api } = await setup();
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();

    const sent = JSON.stringify(api.registerCalls[0].request).toLowerCase();
    for (const forbidden of ['tenant', 'branch', 'userno', 'rate', 'gross', 'billno', 'barcode', 'netamount']) {
      expect(sent).not.toContain(forbidden);
    }
    expect(api.registerCalls[0].request.services).toEqual([{ serviceNo: 7, serviceType: 'ANA', quantity: 1, isStat: false }]);
    expect(api.registerCalls[0].request.payment).toEqual({ mode: 'Cash', amount: 90 });
  });

  it('shows the confirmation with the server-issued IDs after success', async () => {
    const { page, form } = await setup();
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    expect(page.result()?.subjectId).toBe('SP000001');
    expect(page.problem()).toBeNull();
  });

  it('reuses the Idempotency-Key when the same body is retried after an unknown outcome', async () => {
    const api = new MockApi();
    api.registerOutcomes = [http(503, { code: 'dependency-unavailable', title: 'down' }), RESULT];
    const { page, form } = await setup(api);
    fillPatient(form);
    await page.addService(SERVICE);

    await page.submit();
    expect(page.problem()?.retryable).toBe(true);
    await page.submit();

    expect(api.registerCalls.length).toBe(2);
    expect(api.registerCalls[1].key).toBe(api.registerCalls[0].key);
    expect(page.result()).not.toBeNull();
  });

  it('treats a network failure as retryable with the same key', async () => {
    const api = new MockApi();
    api.registerOutcomes = [http(0), RESULT];
    const { page, form } = await setup(api);
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    await page.submit();
    expect(api.registerCalls[1].key).toBe(api.registerCalls[0].key);
  });

  it('uses a new key when the body changed after a failed attempt', async () => {
    const api = new MockApi();
    api.registerOutcomes = [http(503), RESULT];
    const { page, form } = await setup(api);
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    form.patchValue({ firstName: 'Changed' });
    await page.submit();
    expect(api.registerCalls[1].key).not.toBe(api.registerCalls[0].key);
  });

  it('uses a new key after a definite refusal such as a duplicate', async () => {
    const api = new MockApi();
    api.registerOutcomes = [http(409, { code: 'duplicate', title: 'exists' }), RESULT];
    const { page, form } = await setup(api);
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    expect(page.problem()?.retryable).toBe(false);
    await page.submit();
    expect(api.registerCalls[1].key).not.toBe(api.registerCalls[0].key);
  });

  it('shows field errors from a 422 without patient data', async () => {
    const api = new MockApi();
    api.registerOutcomes = [http(422, { code: 'validation-failed', title: 'The request is not valid.', errors: { 'patient.firstName': ['required'] } })];
    const { fixture, page, form } = await setup(api);
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    await fixture.whenStable();
    const text = (fixture.nativeElement as HTMLElement).querySelector('[data-testid=problem]')?.textContent ?? '';
    expect(text).toContain('patient.firstName: required');
  });

  it('warns on a duplicate when the ID number loses focus and clears the warning when there is none', async () => {
    const api = new MockApi();
    api.duplicateOutcome = 1;
    const { page, form } = await setup(api);
    fillPatient(form);
    await page.checkDuplicate();
    expect(page.duplicateMessage()).toContain('already exists');
    api.duplicateOutcome = 0;
    await page.checkDuplicate();
    expect(page.duplicateMessage()).toBeNull();
  });

  it('enforces the server length limits in the form', async () => {
    const { form } = await setup();
    form.patchValue({ firstName: 'x'.repeat(151), identifierValue: 'y'.repeat(41), nationality: 'z'.repeat(16) });
    expect(form.get('firstName')?.hasError('maxlength')).toBe(true);
    expect(form.get('identifierValue')?.hasError('maxlength')).toBe(true);
    expect(form.get('nationality')?.hasError('maxlength')).toBe(true);
  });

  it('resets everything for the next patient', async () => {
    const { page, form } = await setup();
    fillPatient(form);
    await page.addService(SERVICE);
    await page.submit();
    page.newRegistration();
    expect(page.result()).toBeNull();
    expect(form.value.firstName).toBe('');
    expect(page.canSubmit()).toBe(false);
  });
});
