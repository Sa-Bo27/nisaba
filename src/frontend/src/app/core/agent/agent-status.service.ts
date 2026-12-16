import { DestroyRef, Injectable, computed, inject, signal } from '@angular/core';
import { AgentApi } from './agent.api';
import { StatusResponse } from './agent.models';

export type AgentHealth = 'active' | 'stale' | 'failing' | 'idle';

/** État de l'agent, rafraîchi périodiquement et partagé par toute l'interface. */
@Injectable({ providedIn: 'root' })
export class AgentStatusService {
  private readonly agentApi = inject(AgentApi);
  private timer: ReturnType<typeof setInterval> | undefined;

  readonly status = signal<StatusResponse | null>(null);

  /** Horloge de l'interface (rafraîchit les « il y a 12 s »). */
  readonly now = signal(Date.now());

  readonly health = computed<AgentHealth>(() => {
    const status = this.status();
    const lastRun = status?.lastRun;
    if (!status || !lastRun) {
      return 'idle';
    }
    if (lastRun.status === 'Failed') {
      return 'failing';
    }
    // Trois intervalles sans cycle : l'agent est arrêté, en veille, ou bloqué.
    const age = this.now() - new Date(lastRun.finishedAtUtc).getTime();
    return age > status.scanIntervalSeconds * 3000 ? 'stale' : 'active';
  });

  constructor() {
    inject(DestroyRef).onDestroy(() => this.stop());
  }

  start(): void {
    if (this.timer) {
      return;
    }
    this.refresh();
    this.timer = setInterval(() => {
      this.now.set(Date.now());
      this.refresh();
    }, 5000);
  }

  stop(): void {
    clearInterval(this.timer);
    this.timer = undefined;
  }

  refresh(): void {
    this.agentApi.status().subscribe({ next: (status) => this.status.set(status), error: () => undefined });
  }
}
