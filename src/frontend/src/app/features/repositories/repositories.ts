import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { RepositoriesApi } from './repositories.api';
import { eventTone, shortSha } from '../events/event-format';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { RepositorySummary } from './repository.models';
import { RiskBadge } from '../risk/risk-badge';

type SortKey = 'activity' | 'name' | 'pending';

@Component({
  selector: 'app-repositories',
  imports: [FormsModule, RouterLink, TranslatePipe, RiskBadge],
  templateUrl: './repositories.html',
  styleUrls: ['../../shared/page.scss', './repositories.scss'],
})
export class Repositories {
  private readonly repositoriesApi = inject(RepositoriesApi);
  protected readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);

  protected readonly repositories = signal<RepositorySummary[] | null>(null);
  protected readonly search = signal('');
  protected readonly onlyMonitored = signal(true);
  protected readonly sort = signal<SortKey>('activity');

  protected readonly shortSha = shortSha;
  protected readonly eventTone = eventTone;

  protected readonly visible = computed(() => {
    const term = this.search().trim().toLowerCase();
    const filtered = (this.repositories() ?? []).filter(
      (r) =>
        (!this.onlyMonitored() || r.isMonitored) &&
        (!term || r.displayName.toLowerCase().includes(term) || r.path.toLowerCase().includes(term)),
    );
    const byName = (a: RepositorySummary, b: RepositorySummary) =>
      a.displayName.localeCompare(b.displayName, this.i18n.locale(), { sensitivity: 'base' });
    return filtered.sort((a, b) => {
      switch (this.sort()) {
        case 'name':
          return byName(a, b);
        case 'pending':
          return b.pendingChanges - a.pendingChanges || byName(a, b);
        default:
          return (b.lastEventUtc ?? '').localeCompare(a.lastEventUtc ?? '') || byName(a, b);
      }
    });
  });

  constructor() {
    this.load();
    const timer = setInterval(() => this.load(), 20_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  private load(): void {
    this.repositoriesApi.repositories().subscribe({ next: (repositories) => this.repositories.set(repositories), error: () => undefined });
  }
}
