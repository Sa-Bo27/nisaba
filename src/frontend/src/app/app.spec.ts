import { TestBed } from '@angular/core/testing';
import { App } from './app';
import { SessionService } from './core/session/session.service';

describe('App', () => {
  it('affiche l’écran d’accès tant que la session n’est pas ouverte', async () => {
    await TestBed.configureTestingModule({ imports: [App] }).compileComponents();
    const session = TestBed.inject(SessionService);
    session.state.set('locked');

    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('app-gate')).not.toBeNull();
    expect(element.querySelector('app-shell')).toBeNull();
    expect(element.textContent).toContain('--open');
  });
});
