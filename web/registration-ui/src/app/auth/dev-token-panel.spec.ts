import { TestBed } from '@angular/core/testing';
import { DevTokenPanel } from './dev-token-panel';
import { TokenStore } from './auth';

describe('DevTokenPanel', () => {
  async function setup() {
    await TestBed.configureTestingModule({ imports: [DevTokenPanel] }).compileComponents();
    const fixture = TestBed.createComponent(DevTokenPanel);
    await fixture.whenStable();
    return { fixture, tokens: TestBed.inject(TokenStore), root: fixture.nativeElement as HTMLElement };
  }

  it('is shown in development builds and starts signed out', async () => {
    const { root, tokens } = await setup();
    expect(root.querySelector('[data-testid=dev-token]')).not.toBeNull();
    expect(tokens.signedIn()).toBe(false);
  });

  it('keeps a pasted token in memory and lets it be cleared', async () => {
    const { fixture, root, tokens } = await setup();
    const box = root.querySelector('textarea') as HTMLTextAreaElement;
    box.value = '  synthetic.token.value  ';
    (root.querySelector('button') as HTMLButtonElement).click();
    await fixture.whenStable();

    expect(tokens.current()).toBe('synthetic.token.value');
    expect(root.textContent).toContain('A development token is in use');
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);

    (root.querySelector('button') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(tokens.current()).toBeNull();
  });

  it('ignores an empty paste', async () => {
    const { fixture, root, tokens } = await setup();
    (root.querySelector('button') as HTMLButtonElement).click();
    await fixture.whenStable();
    expect(tokens.signedIn()).toBe(false);
  });
});
