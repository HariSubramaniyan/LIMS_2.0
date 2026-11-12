import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { DevTokenPanel } from '../auth/dev-token-panel';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  ApiProblem,
  PricePreview,
  RegisterRequest,
  RegistrationApi,
  RegistrationResult,
  ServiceLine,
  ServiceSearchItem,
  toProblem,
} from '../api/registration-api';

/** Limits are the server's (docs/dto-field-mapping.md); the server stays authoritative. */
export const LIMITS = {
  title: 8,
  name: 150,
  gender: 20,
  mobile: 20,
  email: 50,
  identifierType: 20,
  identifierValue: 40,
  nationality: 15,
  address1: 250,
  city: 20,
} as const;

const DUPLICATE_MESSAGES: Record<number, string> = {
  1: 'A patient with this ID already exists.',
  2: 'This patient already has a visit in the last 24 hours.',
  3: 'This patient has a visit between 6 and 24 hours ago.',
  4: 'This patient has a visit within the last 6 hours.',
};

@Component({
  selector: 'app-registration-page',
  imports: [ReactiveFormsModule, DevTokenPanel],
  templateUrl: './registration-page.html',
  styleUrl: './registration-page.css',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RegistrationPage {
  protected readonly limits = LIMITS;
  private readonly api = inject(RegistrationApi);
  private readonly fb = inject(NonNullableFormBuilder);

  protected readonly form = this.fb.group({
    title: ['', [Validators.required, Validators.maxLength(LIMITS.title)]],
    firstName: ['', [Validators.required, Validators.maxLength(LIMITS.name)]],
    middleName: ['', [Validators.maxLength(LIMITS.name)]],
    lastName: ['', [Validators.required, Validators.maxLength(LIMITS.name)]],
    gender: ['', [Validators.required, Validators.maxLength(LIMITS.gender)]],
    dob: [''],
    age: [null as number | null, [Validators.min(0)]],
    ageType: [''],
    mobile: ['', [Validators.maxLength(LIMITS.mobile)]],
    email: ['', [Validators.maxLength(LIMITS.email)]],
    identifierType: ['', [Validators.required, Validators.maxLength(LIMITS.identifierType)]],
    identifierValue: ['', [Validators.required, Validators.maxLength(LIMITS.identifierValue)]],
    nationality: ['', [Validators.maxLength(LIMITS.nationality)]],
    address1: ['', [Validators.maxLength(LIMITS.address1)]],
    city: ['', [Validators.maxLength(LIMITS.city)]],
    encounterType: [''],
    paymentAmount: [0, [Validators.required, Validators.min(0)]],
  });

  // Services and prices
  protected readonly searchText = signal('');
  protected readonly searchResults = signal<ServiceSearchItem[]>([]);
  protected readonly searching = signal(false);
  protected readonly selected = signal<ServiceSearchItem[]>([]);
  protected readonly preview = signal<PricePreview | null>(null);
  protected readonly pricing = signal(false);

  // Duplicate check, submit and result
  protected readonly duplicateMessage = signal<string | null>(null);
  protected readonly submitting = signal(false);
  protected readonly problem = signal<ApiProblem | null>(null);
  protected readonly result = signal<RegistrationResult | null>(null);

  // Form control values are not signals: mirror the amount so the due figure follows what the user types.
  private readonly paymentAmount = toSignal(this.form.controls.paymentAmount.valueChanges, {
    initialValue: this.form.controls.paymentAmount.value,
  });
  protected readonly net = computed(() => this.preview()?.net ?? 0);
  protected readonly due = computed(() => Math.max(0, this.net() - (this.paymentAmount() || 0)));
  protected readonly canSubmit = computed(() => !this.submitting() && this.selected().length > 0 && this.preview() !== null);

  // One Idempotency-Key per logical submission: reused when the same body is retried after an unknown
  // outcome, replaced as soon as the body changes (the server rejects a key reused with a different body).
  private idempotencyKey: string | null = null;
  private sentBody: string | null = null;
  private searchTimer: ReturnType<typeof setTimeout> | undefined;

  protected onSearchInput(text: string): void {
    this.searchText.set(text);
    clearTimeout(this.searchTimer);
    if (text.trim().length < 2) {
      this.searchResults.set([]);
      return;
    }
    this.searchTimer = setTimeout(() => void this.runSearch(text.trim()), 300);
  }

  private async runSearch(text: string): Promise<void> {
    this.searching.set(true);
    try {
      this.searchResults.set(await this.api.searchServices(text));
    } catch (error) {
      this.problem.set(toProblem(error));
      this.searchResults.set([]);
    } finally {
      this.searching.set(false);
    }
  }

  protected async addService(item: ServiceSearchItem): Promise<void> {
    if (this.selected().some((s) => s.serviceType === item.serviceType && s.serviceNo === item.serviceNo)) return;
    this.selected.update((list) => [...list, item]);
    this.searchResults.set([]);
    this.searchText.set('');
    await this.refreshPrice();
  }

  protected async removeService(item: ServiceSearchItem): Promise<void> {
    this.selected.update((list) => list.filter((s) => s !== item));
    await this.refreshPrice();
  }

  private lines(): ServiceLine[] {
    return this.selected().map((s) => ({ serviceNo: s.serviceNo, serviceType: s.serviceType, quantity: 1, isStat: false }));
  }

  private async refreshPrice(): Promise<void> {
    if (this.selected().length === 0) {
      this.preview.set(null);
      this.form.controls.paymentAmount.setValue(0);
      return;
    }
    this.pricing.set(true);
    this.problem.set(null);
    try {
      const priced = await this.api.previewPrice(this.lines(), {});
      this.preview.set(priced);
      this.form.controls.paymentAmount.setValue(priced.net);
    } catch (error) {
      this.preview.set(null);
      this.problem.set(toProblem(error));
    } finally {
      this.pricing.set(false);
    }
  }

  protected async checkDuplicate(): Promise<void> {
    const { identifierType, identifierValue } = this.form.controls;
    this.duplicateMessage.set(null);
    if (identifierType.invalid || identifierValue.invalid) return;
    try {
      const outcome = await this.api.checkDuplicate({ type: identifierType.value, value: identifierValue.value });
      this.duplicateMessage.set(outcome.outcome === 0 ? null : (DUPLICATE_MESSAGES[outcome.outcome] ?? 'A matching patient exists.'));
    } catch {
      // The check is advisory here; the server enforces it again when the registration is submitted.
      this.duplicateMessage.set(null);
    }
  }

  protected async submit(): Promise<void> {
    this.problem.set(null);
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }
    if (!this.canSubmit()) return;

    const request = this.buildRequest();
    const body = JSON.stringify(request);
    if (this.idempotencyKey === null || this.sentBody !== body) {
      this.idempotencyKey = crypto.randomUUID();
      this.sentBody = body;
    }

    this.submitting.set(true);
    try {
      this.result.set(await this.api.register(request, this.idempotencyKey));
      this.idempotencyKey = null;
      this.sentBody = null;
    } catch (error) {
      const problem = toProblem(error);
      this.problem.set(problem);
      // A definite answer (validation, duplicate, forbidden, key conflict) ends this attempt; an unknown
      // outcome keeps the key so a retry returns the original result instead of registering twice.
      if (!problem.retryable) {
        this.idempotencyKey = null;
        this.sentBody = null;
      }
    } finally {
      this.submitting.set(false);
    }
  }

  protected newRegistration(): void {
    this.form.reset();
    this.selected.set([]);
    this.preview.set(null);
    this.result.set(null);
    this.problem.set(null);
    this.duplicateMessage.set(null);
  }

  private buildRequest(): RegisterRequest {
    const v = this.form.getRawValue();
    const text = (s: string): string | undefined => (s.trim() === '' ? undefined : s.trim());
    return {
      patient: {
        title: v.title.trim(),
        firstName: v.firstName.trim(),
        middleName: text(v.middleName),
        lastName: v.lastName.trim(),
        gender: v.gender.trim(),
        dob: text(v.dob),
        age: v.age ?? undefined,
        ageType: text(v.ageType),
        mobile: text(v.mobile),
        email: text(v.email),
        identifiers: [{ type: v.identifierType.trim(), value: v.identifierValue.trim() }],
        nationality: text(v.nationality),
        address: text(v.address1) || text(v.city) ? { line1: text(v.address1), city: text(v.city) } : undefined,
      },
      visit: { encounterType: text(v.encounterType) },
      services: this.lines(),
      payment: { mode: 'Cash', amount: v.paymentAmount },
    };
  }

  protected problemSummary(): string[] {
    const problem = this.problem();
    if (!problem) return [];
    return Object.entries(problem.fieldErrors).map(([field, messages]) => `${field}: ${messages.join(', ')}`);
  }
}
