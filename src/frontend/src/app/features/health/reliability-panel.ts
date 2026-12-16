import { Component, DestroyRef, computed, effect, inject, signal, untracked } from '@angular/core';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { PeriodOption, PeriodPicker } from '../../shared/period-picker';
import { HealthApi } from './health.api';
import { ReliabilityAttention, ReliabilityReport, StorageSample } from './health.models';

const REFRESH_MS = 5 * 60_000;

/** L'agent garde 90 jours de métriques de fiabilité. */
const PERIODS: readonly PeriodOption[] = [
  { hours: 168, label: 'periods.d7' },
  { hours: 720, label: 'periods.d30' },
  { hours: 2160, label: 'periods.d90' },
];

/**
 * Fiabilité de l'agent (D29) : démarrages, arrêts non propres, santé de chaque dépôt, volume de l'historique,
 * versions installées. Données locales uniquement, calculées par l'agent.
 */
@Component({
  selector: 'app-reliability-panel',
  imports: [TranslatePipe, PeriodPicker],
  templateUrl: './reliability-panel.html',
  styleUrls: ['../../shared/page.scss', './health.scss', './reliability-panel.scss'],
})
export class ReliabilityPanel {
  private readonly api = inject(HealthApi);
  protected readonly i18n = inject(I18nService);

  protected readonly periods = PERIODS;
  protected readonly hours = signal<number | null>(168);
  protected readonly report = signal<ReliabilityReport | null>(null);
  protected readonly failed = signal(false);

  protected readonly tiles = computed(() => {
    const report = this.report();
    const sessions = report?.sessions;
    const cycles = report?.cycles;
    return [
      { label: 'reliability.starts', value: sessions ? this.i18n.number(sessions.starts) : '—', warn: false },
      { label: 'reliability.unclean', value: sessions ? this.i18n.number(sessions.unclean) : '—', warn: (sessions?.unclean ?? 0) > 0 },
      {
        label: 'reliability.medianSession',
        value: sessions?.medianSessionHours == null ? '—' : this.i18n.duration(sessions.medianSessionHours * 3600),
        warn: false,
      },
      { label: 'reliability.failedCycles', value: cycles ? this.i18n.percent(cycles.failedRate) : '—', warn: (cycles?.failedRate ?? 0) > 0 },
      { label: 'reliability.version', value: sessions?.currentVersion ?? '—', warn: false },
      {
        label: 'reliability.database',
        value: report?.storage.currentBytes == null ? '—' : this.i18n.bytes(report.storage.currentBytes),
        warn: report?.attention.some((a) => a.code === 'largeDatabase') ?? false,
      },
    ];
  });

  /** Courbe de la taille de la base, en coordonnées d'un viewBox 300 × 60. */
  protected readonly storagePath = computed(() => sparkline(this.report()?.storage.samples ?? []));

  constructor() {
    effect(() => {
      const days = Math.round((this.hours() ?? 168) / 24);
      untracked(() => this.load(days));
    });
    const timer = setInterval(() => this.load(Math.round((this.hours() ?? 168) / 24)), REFRESH_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected attentionText(item: ReliabilityAttention): string {
    const values = { ...item.values };
    if (item.code === 'unreliableRepository') values['rate'] = this.i18n.percent(Number(values['rate']));
    if (item.code === 'largeDatabase') values['bytes'] = this.i18n.bytes(Number(values['bytes']));
    if (item.code === 'slowCycles') {
      values['p95Ms'] = this.formatMs(Number(values['p95Ms']));
      values['intervalMs'] = this.formatMs(Number(values['intervalMs']));
    }
    return this.i18n.t(`attention.${item.code}`, values);
  }

  protected formatMs(value: number): string {
    return value >= 1000 ? `${this.i18n.number(value / 1000, { maximumFractionDigits: 1 })} s` : `${this.i18n.number(Math.round(value))} ms`;
  }

  private load(days: number): void {
    this.api.reliability(days).subscribe({
      next: (report) => {
        this.report.set(report);
        this.failed.set(false);
      },
      error: () => this.failed.set(true),
    });
  }
}

export function sparkline(samples: StorageSample[]): string | null {
  if (samples.length < 2) return null;
  const values = samples.map((s) => s.databaseBytes);
  const min = Math.min(...values);
  const range = Math.max(...values) - min || 1;
  return values
    .map((v, i) => {
      const x = (i / (values.length - 1)) * 300;
      const y = 56 - ((v - min) / range) * 52;
      return `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`;
    })
    .join(' ');
}
