import { Component, inject, input } from '@angular/core';
import { TranslatePipe } from '../core/i18n/i18n.service';
import { SessionService, SessionState } from '../core/session/session.service';

/** Écran plein avant l'ouverture de session : vérification, accès protégé, agent injoignable. */
@Component({
  selector: 'app-gate',
  imports: [TranslatePipe],
  template: `
    <div class="gate">
      <section class="card glass" role="status">
        <div class="orb" [class]="'orb orb-' + state()" aria-hidden="true"></div>
        <div class="eyebrow">{{ 'app.name' | t }}</div>
        @switch (state()) {
          @case ('checking') {
            <h1>{{ 'session.checking' | t }}</h1>
          }
          @case ('locked') {
            <h1>{{ 'session.lockedTitle' | t }}</h1>
            <p class="muted">{{ 'session.lockedBody' | t }}</p>
            <code class="command">Nisaba --open</code>
          }
          @default {
            <h1>{{ 'session.offlineTitle' | t }}</h1>
            <p class="muted">{{ 'session.offlineBody' | t }}</p>
            <button type="button" (click)="session.verify()">{{ 'session.retry' | t }}</button>
          }
        }
      </section>
    </div>
  `,
  styles: `
    .gate {
      min-height: 100vh;
      display: grid;
      place-items: center;
      padding: 24px;
    }

    .card {
      width: min(520px, 100%);
      padding: 40px 36px;
      text-align: center;
    }

    h1 {
      margin: 10px 0 12px;
      font-size: var(--fs-xl);
      font-weight: 600;
    }

    p {
      margin: 0 0 20px;
    }

    .command {
      display: inline-block;
      padding: 10px 16px;
      color: var(--cyan);
      border: 1px solid var(--accent-border);
    }

    .orb {
      --orb: var(--cyan);
      width: 64px;
      height: 64px;
      margin: 0 auto 20px;
      border-radius: 50%;
      background: radial-gradient(circle at 35% 30%, color-mix(in srgb, white 40%, transparent), var(--orb) 45%, transparent 72%);
      box-shadow: 0 0 20px color-mix(in srgb, var(--orb) 35%, transparent);
      animation: breathe 3s ease-in-out infinite;
    }

    .orb-locked { --orb: var(--violet); }
    .orb-offline { --orb: var(--danger); }

    @keyframes breathe {
      50% {
        transform: scale(0.9);
        opacity: 0.7;
      }
    }
  `,
})
export class Gate {
  protected readonly session = inject(SessionService);
  readonly state = input.required<SessionState>();
}
