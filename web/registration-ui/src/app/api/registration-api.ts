import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

// Shapes follow docs/api-contract.md. The browser never sends tenant, branch, user, rates, totals, IDs or
// barcodes: those are resolved on the server.

export interface Identifier {
  type: string;
  value: string;
}

export interface Address {
  line1?: string;
  line2?: string;
  area?: string;
  city?: string;
  state?: string;
  country?: string;
  pincode?: number;
}

export interface PatientInput {
  existingSubjectNo?: number;
  title: string;
  firstName: string;
  middleName?: string;
  lastName: string;
  gender: string;
  dob?: string; // yyyy-MM-dd
  age?: number;
  ageType?: string;
  mobile?: string;
  email?: string;
  identifiers: Identifier[];
  address?: Address;
  nationality?: string;
}

export interface VisitInput {
  encounterType?: string;
  referralType?: string;
  referringClientNo?: number;
  doctorNo?: number;
  priceListNo?: number;
  visitPurposeCode?: string;
  roomDetails?: string;
  hospitalDepartment?: string;
}

export interface ServiceLine {
  serviceNo: number;
  serviceType: 'ANA' | 'GRP' | 'PRO';
  quantity: number;
  isStat: boolean;
}

export interface RegisterRequest {
  patient: PatientInput;
  visit: VisitInput;
  services: ServiceLine[];
  payment: { mode: 'Cash'; amount: number };
}

export interface RegistrationResult {
  subjectEncounterNo: number;
  subjectId: string;
  encounterId: string;
  billNo: string;
  netAmount: number;
  paidAmount: number;
  dueAmount: number;
  barcodeStatus: string;
}

export interface ServiceSearchItem {
  serviceType: 'ANA' | 'GRP' | 'PRO';
  serviceNo: number;
  serviceCode: string;
  serviceName: string;
  displayText?: string;
  cptCode?: string;
}

export interface PriceLine {
  serviceNo: number;
  serviceType: string;
  serviceCode: string;
  serviceName: string;
  rate: number;
  discount: number;
  net: number;
}

export interface PricePreview {
  lines: PriceLine[];
  gross: number;
  discount: number;
  net: number;
}

export interface DuplicateCheckResult {
  outcome: number;
  meaning: string;
}

/** What the UI needs from an error response. Never contains patient data (the server sends none). */
export interface ApiProblem {
  status: number;
  code: string;
  title: string;
  correlationId?: string;
  fieldErrors: Record<string, string[]>;
  /** True when the same Idempotency-Key may be retried with the same body (no definite answer yet). */
  retryable: boolean;
}

export function toProblem(error: unknown): ApiProblem {
  if (error instanceof HttpErrorResponse) {
    const body = (error.error ?? {}) as Record<string, unknown>;
    const status = error.status;
    return {
      status,
      code: typeof body['code'] === 'string' ? body['code'] : status === 0 ? 'network-error' : 'error',
      title: typeof body['title'] === 'string' ? body['title'] : 'The request failed.',
      correlationId: typeof body['correlationId'] === 'string' ? body['correlationId'] : undefined,
      fieldErrors: (body['errors'] as Record<string, string[]>) ?? {},
      // No response, a gateway failure, or a server fault: the registration may or may not have happened.
      retryable: status === 0 || status >= 500,
    };
  }
  return { status: -1, code: 'unexpected', title: 'Something went wrong.', fieldErrors: {}, retryable: false };
}

@Injectable({ providedIn: 'root' })
export class RegistrationApi {
  private readonly http = inject(HttpClient);
  private readonly base = '/api/v1';

  register(request: RegisterRequest, idempotencyKey: string): Promise<RegistrationResult> {
    return firstValueFrom(
      this.http.post<RegistrationResult>(`${this.base}/registrations`, request, {
        headers: { 'Idempotency-Key': idempotencyKey },
      }),
    );
  }

  searchServices(text: string): Promise<ServiceSearchItem[]> {
    return firstValueFrom(
      this.http.get<ServiceSearchItem[]>(`${this.base}/services`, { params: { search: text } }),
    );
  }

  previewPrice(services: ServiceLine[], visit: VisitInput): Promise<PricePreview> {
    return firstValueFrom(
      this.http.post<PricePreview>(`${this.base}/registrations/price-preview`, {
        services,
        referralType: visit.referralType,
        referringClientNo: visit.referringClientNo,
        doctorNo: visit.doctorNo,
        priceListNo: visit.priceListNo,
      }),
    );
  }

  checkDuplicate(identifier: Identifier, existingSubjectNo?: number): Promise<DuplicateCheckResult> {
    return firstValueFrom(
      this.http.post<DuplicateCheckResult>(`${this.base}/registrations/duplicate-check`, {
        identifierType: identifier.type,
        identifierValue: identifier.value,
        existingSubjectNo,
      }),
    );
  }
}
