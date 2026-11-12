import { HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';

/**
 * Holds the bearer token in memory only (never localStorage), so a page reload signs the user out. How a
 * token is obtained is NOT decided yet (the real OAuth 2.0 login is a separate design), so nothing here
 * logs anyone in; whatever supplies the token calls set().
 */
@Injectable({ providedIn: 'root' })
export class TokenStore {
  private readonly token = signal<string | null>(null);
  readonly signedIn = () => this.token() !== null;

  set(token: string | null): void {
    this.token.set(token);
  }

  current(): string | null {
    return this.token();
  }
}

/** Adds the bearer token to calls to this application's API only. */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const token = inject(TokenStore).current();
  if (token && request.url.startsWith('/api/')) {
    request = request.clone({ setHeaders: { Authorization: `Bearer ${token}` } });
  }
  return next(request);
};
