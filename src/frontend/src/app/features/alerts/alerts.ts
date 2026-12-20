import { Component, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { RiskApi } from '../risk/risk.api';
import { AlertsApi } from './alerts.api';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { AlertQuery, AlertRecord, AlertSeverity, RuleCode, RuleSet } from './alert.models';
import { AlertList } from './alert-list';
import { StatusIcon } from '../../shared/status-icon';

const RULES: RuleCode[] = ['protectedBranchCommit', 'sensitiveFile', 'highRiskChange', 'mergeConflict', 'collectionFailing'];
const SEVERITIES: AlertSeverity[] = ['Critical', 'Warning', 'Info'];

@Component({
  selector: 'app-alerts',
  imports: [FormsModule, TranslatePipe, AlertList, StatusIcon],
  templateUrl: './alerts.html',
  styleUrl: './alerts.scss',
})
export class Alerts {
  private readonly alertsApi = inject(AlertsApi);
  private readonly riskApi = inject(RiskApi);
  private readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);

  protected readonly allRules = RULES;
  protected readonly allSeverities = SEVERITIES;

  protected readonly onlyOpen = signal(true);
  protected readonly severity = signal<AlertSeverity | null>(null);
  protected readonly rule = signal<RuleCode | null>(null);

  protected readonly alerts = signal<AlertRecord[] | null>(null);
  protected readonly nextBefore = signal<number | null>(null);
  protected readonly loading = signal(false);
  protected readonly rules = signal<RuleSet | null>(null);
  protected readonly highThreshold = signal<number | null>(null);

  constructor() {
    this.alertsApi.rules().subscribe({ next: (rules) => this.rules.set(rules), error: () => undefined });
    this.riskApi.riskProfile().subscribe({ next: (r) => this.highThreshold.set(r.profile.highThreshold), error: () => undefined });

    effect(() => {
      const query = this.query();
      untracked(() => this.load(query, false));
    });

    // Nouvelles alertes au fil des cycles de l'agent.
    const timer = setInterval(() => this.load(this.query(), false), 20_000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected acknowledge(alert: AlertRecord): void {
    this.alertsApi.acknowledgeAlert(alert.id).subscribe({ complete: () => this.refresh(), error: () => this.refresh() });
  }

  protected acknowledgeAll(): void {
    this.alertsApi.acknowledgeAllAlerts().subscribe({ next: () => this.refresh(), error: () => this.refresh() });
  }

  protected loadMore(): void {
    const before = this.nextBefore();
    if (before !== null && !this.loading()) {
      this.load({ ...this.query(), before }, true);
    }
  }

  protected hasOpen(): boolean {
    return (this.alerts() ?? []).some((a) => a.acknowledgedAtUtc === null);
  }

  private refresh(): void {
    this.load(this.query(), false);
    this.agent.refresh();
  }

  private query(): AlertQuery {
    return {
      open: this.onlyOpen() || undefined,
      severity: this.severity() ?? undefined,
      rule: this.rule() ?? undefined,
      limit: 100,
    };
  }

  private load(query: AlertQuery, append: boolean): void {
    this.loading.set(true);
    this.alertsApi.alerts(query).subscribe({
      next: (page) => {
        this.alerts.update((alerts) => (append ? [...(alerts ?? []), ...page.items] : page.items));
        this.nextBefore.set(page.nextBefore);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }
}
