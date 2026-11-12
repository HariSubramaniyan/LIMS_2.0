import { ChangeDetectionStrategy, Component, inject, isDevMode, signal } from '@angular/core';
import { TokenStore } from './auth';

/**
 * Development-only helper: paste a token printed by the Registration.DevTokens tool. It renders nothing
 * outside development builds. The token stays in memory (never localStorage) and is attached to /api/ calls.
 * It is a stand-in until the real OAuth 2.0 login exists.
 */
@Component({
  selector: 'app-dev-token-panel',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (visible) {
      <section class="dev" data-testid="dev-token">
        <strong>Development sign-in</strong>
        @if (signedIn()) {
          <span> A development token is in use. </span>
          <button type="button" (click)="clear()">Clear token</button>
        } @else {
          <label>Paste a development token
            <textarea rows="2" #box autocomplete="off"></textarea>
          </label>
          <button type="button" (click)="use(box.value)">Use token</button>
        }
      </section>
    }
  `,
  styles: `
    .dev { background: #fff7e0; border: 1px dashed #8a4b00; border-radius: 6px; padding: 8px 12px; margin-bottom: 16px; color: #3a2a00; }
    textarea { width: 100%; font: inherit; }
  `,
})
export class DevTokenPanel {
  private readonly tokens = inject(TokenStore);
  protected readonly visible = isDevMode();
  protected readonly signedIn = signal(this.tokens.signedIn());

  protected use(token: string): void {
    const trimmed = token.trim();
    if (trimmed === '') return;
    this.tokens.set(trimmed);
    this.signedIn.set(true);
  }

  protected clear(): void {
    this.tokens.set(null);
    this.signedIn.set(false);
  }
}
