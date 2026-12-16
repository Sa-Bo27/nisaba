import { Component, computed, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AgentStatusService } from '../core/agent/agent-status.service';
import { SessionApi } from '../core/session/session.api';
import { I18nService, Language, TranslatePipe } from '../core/i18n/i18n.service';
import { SessionService } from '../core/session/session.service';

interface NavItem {
  path: string;
  label: string;
  icon: string;
}

/** Cadre de l'application : navigation en verre, état de l'agent, choix de la langue. */
@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslatePipe],
  templateUrl: './shell.html',
  styleUrl: './shell.scss',
})
export class Shell {
  protected readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);
  private readonly sessionApi = inject(SessionApi);
  private readonly session = inject(SessionService);

  protected readonly languages: Language[] = ['fr', 'en'];

  // Tracés SVG (24×24, trait) : pas de bibliothèque d'icônes à charger.
  protected readonly nav: NavItem[] = [
    { path: '/dashboard', label: 'nav.dashboard', icon: 'M3 13h8V3H3zm10 8h8V11h-8zM3 21h8v-6H3zm10-18v6h8V3z' },
    { path: '/repositories', label: 'nav.repositories', icon: 'M6 3v12M18 9a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM6 21a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM18 9a9 9 0 0 1-9 9' },
    { path: '/events', label: 'nav.events', icon: 'M12 8v4l3 3M3 12a9 9 0 1 0 18 0 9 9 0 0 0-18 0z' },
    { path: '/health', label: 'nav.health', icon: 'M3 12h4l3-8 4 16 3-8h4' },
    { path: '/reports', label: 'nav.reports', icon: 'M4 4h16v16H4zM4 7l8 6 8-6M8 17h8' },
    { path: '/alerts', label: 'nav.alerts', icon: 'M6 8a6 6 0 1 1 12 0c0 7 3 9 3 9H3s3-2 3-9M10.3 21a1.94 1.94 0 0 0 3.4 0' },
  ];

  /** Alertes ouvertes, pour le badge de navigation (rafraîchi avec l'état de l'agent). */
  protected readonly openAlerts = computed(() => this.agent.status()?.alerts ?? null);

  protected readonly lastCycle = computed(() => {
    const run = this.agent.status()?.lastRun;
    return run ? this.i18n.relative(run.finishedAtUtc, this.agent.now()) : null;
  });

  constructor() {
    this.agent.start();
  }

  protected signOut(): void {
    this.sessionApi.closeSession().subscribe({ complete: () => this.session.markLocked(), error: () => this.session.markLocked() });
  }
}
