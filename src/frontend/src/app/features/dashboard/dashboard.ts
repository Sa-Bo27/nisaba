import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { AlertsApi } from '../alerts/alerts.api';
import { EventsApi } from '../events/events.api';
import { HealthApi } from '../health/health.api';
import { RepositoriesApi } from '../repositories/repositories.api';
import { shortSha } from '../events/event-format';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { AlertRecord } from '../alerts/alert.models';
import { EventRecord } from '../events/event.models';
import { AttentionItem, HistoryReport } from '../health/health.models';
import { RepositorySummary } from '../repositories/repository.models';
import { AlertList } from '../alerts/alert-list';
import { EventTimeline } from '../events/event-timeline';
import { StatusIcon } from '../../shared/status-icon';

const REFRESH_MS = 20_000;

@Component({
  selector: 'app-dashboard',
  imports: [RouterLink, TranslatePipe, EventTimeline, AlertList, StatusIcon],
  templateUrl: './dashboard.html',
  styleUrl: './dashboard.scss',
})
export class Dashboard {
  private readonly alertsApi = inject(AlertsApi);
  private readonly eventsApi = inject(EventsApi);
  private readonly healthApi = inject(HealthApi);
  private readonly repositoriesApi = inject(RepositoriesApi);
  protected readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);

  protected readonly report = signal<HistoryReport | null>(null);
  protected readonly repositories = signal<RepositorySummary[]>([]);
  protected readonly events = signal<EventRecord[]>([]);
  protected readonly loaded = signal(false);
  protected readonly openAlerts = signal<AlertRecord[]>([]);

  protected readonly shortSha = shortSha;

  protected readonly monitoredCount = computed(() => this.repositories().filter((r) => r.isMonitored).length);

  /** Part des dépôts connus encore surveillés (les autres n'ont pas été retrouvés à la dernière découverte). */
  protected readonly monitoredShare = computed(() => {
    const total = this.repositories().length;
    return total === 0 ? 0 : this.monitoredCount() / total;
  });

  protected readonly commitCount = computed(() => (this.report()?.repositories ?? []).reduce((sum, r) => sum + r.commits, 0));

  /** Dépôts les plus récemment actifs. */
  protected readonly topRepositories = computed(() =>
    [...this.repositories()]
      .sort((a, b) => (b.lastEventUtc ?? '').localeCompare(a.lastEventUtc ?? '') || b.pendingChanges - a.pendingChanges)
      .slice(0, 6),
  );

  protected readonly coverage = computed(() => {
    const runs = this.report()?.runs;
    return runs ? this.i18n.percent(runs.coverage) : '—';
  });

  protected readonly medianCycle = computed(() => this.formatMs(this.report()?.runs?.medianMs));

  protected readonly p95Cycle = computed(() => {
    const p95 = this.report()?.runs?.p95Ms;
    return p95 == null ? null : this.formatMs(p95);
  });

  constructor() {
    this.load();
    const timer = setInterval(() => this.load(), REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected attentionText(item: AttentionItem): string {
    const values = { ...item.values };
    if (item.code === 'lowCoverage') {
      values['coverage'] = this.i18n.percent(Number(values['coverage']));
    }
    return this.i18n.t(`attention.${item.code}`, values);
  }

  private formatMs(value: number | null | undefined): string {
    return value == null ? '—' : `${this.i18n.number(Math.round(value))} ms`;
  }

  private load(): void {
    forkJoin({
      report: this.healthApi.report(24),
      repositories: this.repositoriesApi.repositories(),
      events: this.eventsApi.events({ limit: 12 }),
      alerts: this.alertsApi.alerts({ open: true, limit: 3 }),
    }).subscribe({
      next: ({ report, repositories, events, alerts }) => {
        this.openAlerts.set(alerts.items);
        this.report.set(report);
        this.repositories.set(repositories);
        this.events.set(events.items);
        this.loaded.set(true);
      },
      error: () => undefined, // L'intercepteur bascule sur l'écran « verrouillé » ou « hors ligne ».
    });
  }
}
