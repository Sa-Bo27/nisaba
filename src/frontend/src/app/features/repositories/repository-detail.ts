import { HttpErrorResponse } from '@angular/common/http';
import { Component, effect, inject, input, numberAttribute, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { EventsApi } from '../events/events.api';
import { RiskApi } from '../risk/risk.api';
import { RepositoriesApi } from './repositories.api';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { EventRecord } from '../events/event.models';
import { FileChangeKind, RepositoryDetail } from './repository.models';
import { EventTimeline } from '../events/event-timeline';
import { RiskPanel } from '../risk/risk-panel';
import { StatusIcon } from '../../shared/status-icon';

const KIND_TONES: Record<FileChangeKind, string> = {
  Modified: 'tone-modified',
  Added: 'tone-added',
  Deleted: 'tone-deleted',
  Renamed: 'tone-branch',
  Untracked: 'tone-neutral',
  Conflicted: 'tone-conflict',
};

@Component({
  selector: 'app-repository-detail',
  imports: [RouterLink, TranslatePipe, EventTimeline, RiskPanel, StatusIcon],
  templateUrl: './repository-detail.html',
  styleUrl: './repository-detail.scss',
})
export class RepositoryDetailPage {
  private readonly eventsApi = inject(EventsApi);
  private readonly repositoriesApi = inject(RepositoriesApi);
  private readonly riskApi = inject(RiskApi);
  protected readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);

  /** Paramètre de route :id (liaison des entrées de composant par le routeur). */
  readonly id = input.required({ transform: numberAttribute });

  protected readonly detail = signal<RepositoryDetail | null>(null);
  protected readonly notFound = signal(false);
  protected readonly events = signal<EventRecord[]>([]);
  protected readonly nextBefore = signal<number | null>(null);
  protected readonly loadingMore = signal(false);
  protected readonly thresholds = signal<{ medium: number; high: number } | null>(null);

  constructor() {
    this.riskApi.riskProfile().subscribe({
      next: (r) => this.thresholds.set({ medium: r.profile.mediumThreshold, high: r.profile.highThreshold }),
      error: () => undefined,
    });
    effect(() => this.load(this.id()));
  }

  protected kindTone(kind: FileChangeKind): string {
    return KIND_TONES[kind];
  }

  protected loadMore(): void {
    const before = this.nextBefore();
    if (before === null || this.loadingMore()) {
      return;
    }
    this.loadingMore.set(true);
    this.eventsApi.events({ repositoryId: this.id(), before, limit: 50 }).subscribe({
      next: (page) => {
        this.events.update((events) => [...events, ...page.items]);
        this.nextBefore.set(page.nextBefore);
        this.loadingMore.set(false);
      },
      error: () => this.loadingMore.set(false),
    });
  }

  private load(id: number): void {
    this.detail.set(null);
    this.notFound.set(false);
    this.repositoriesApi.repository(id).subscribe({
      next: (detail) => this.detail.set(detail),
      error: (error: unknown) => this.notFound.set(error instanceof HttpErrorResponse && error.status === 404),
    });
    this.eventsApi.events({ repositoryId: id, limit: 50 }).subscribe({
      next: (page) => {
        this.events.set(page.items);
        this.nextBefore.set(page.nextBefore);
      },
      error: () => undefined,
    });
  }
}
