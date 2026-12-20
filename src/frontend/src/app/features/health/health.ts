import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { forkJoin } from 'rxjs';
import { HealthApi } from './health.api';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { AgentRunStatus } from '../../core/agent/agent.models';
import { HealthTimeline, HistoryReport } from './health.models';
import { AvailabilityStrip } from './charts/availability-strip';
import { DurationChart } from './charts/duration-chart';
import { StatusBar } from './charts/status-bar';
import { PERIODS, PeriodPicker } from '../../shared/period-picker';
import { ReliabilityPanel } from './reliability-panel';
import { StoragePanel } from './storage-panel';
import { StatusIcon } from '../../shared/status-icon';

const REFRESH_MS = 60_000;

@Component({
  selector: 'app-health',
  imports: [TranslatePipe, PeriodPicker, DurationChart, StatusBar, AvailabilityStrip, ReliabilityPanel, StoragePanel, StatusIcon],
  templateUrl: './health.html',
  styleUrl: './health.scss',
})
export class Health {
  private readonly healthApi = inject(HealthApi);
  protected readonly i18n = inject(I18nService);

  /** L'agent conserve 30 jours de cycles : pas de préréglage « Tout ». */
  protected readonly periods = PERIODS.filter((p) => p.hours !== null);
  protected readonly hours = signal<number | null>(24);

  protected readonly timeline = signal<HealthTimeline | null>(null);
  protected readonly report = signal<HistoryReport | null>(null);
  protected readonly loading = signal(false);
  protected readonly showTable = signal(false);

  protected readonly statusCounts = computed<Partial<Record<AgentRunStatus, number>>>(() => this.report()?.runs?.statuses ?? {});

  protected readonly tiles = computed(() => {
    const runs = this.report()?.runs;
    const ms = (value: number | null | undefined) => (value == null ? '—' : this.formatMs(value));
    return [
      { label: 'health.cycles', value: runs ? this.i18n.number(runs.count) : '—' },
      { label: 'health.coverage', value: runs ? this.i18n.percent(runs.coverage) : '—' },
      { label: 'health.median', value: ms(runs?.medianMs) },
      { label: 'health.p95', value: ms(runs?.p95Ms) },
      { label: 'health.max', value: ms(runs?.maxMs) },
      { label: 'health.stretched', value: runs ? this.i18n.number(runs.stretchedBySleep) : '—' },
    ];
  });

  protected readonly longestGaps = computed(() =>
    [...(this.timeline()?.gaps ?? [])].sort((a, b) => this.span(b) - this.span(a)).slice(0, 10),
  );

  protected readonly inactiveTotal = computed(() => (this.timeline()?.gaps ?? []).reduce((sum, gap) => sum + this.span(gap), 0));

  constructor() {
    effect(() => {
      const hours = this.hours() ?? 24;
      untracked(() => this.load(hours));
    });
    const timer = setInterval(() => this.load(this.hours() ?? 24), REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected span(gap: { fromUtc: string; toUtc: string }): number {
    return (Date.parse(gap.toUtc) - Date.parse(gap.fromUtc)) / 1000;
  }

  protected formatMs(value: number): string {
    return value >= 1000 ? `${this.i18n.number(value / 1000, { maximumFractionDigits: 1 })} s` : `${this.i18n.number(Math.round(value))} ms`;
  }

  /** Les graphiques gardent leur rendu précédent, estompé, pendant le rechargement. */
  private load(hours: number): void {
    this.loading.set(true);
    forkJoin({ timeline: this.healthApi.health(hours, 96), report: this.healthApi.report(hours) }).subscribe({
      next: ({ timeline, report }) => {
        this.timeline.set(timeline);
        this.report.set(report);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }
}
