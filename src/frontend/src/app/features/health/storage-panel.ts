import { Component, inject, signal } from '@angular/core';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { HealthApi } from './health.api';
import { RetentionPolicy, StorageInfo } from './health.models';

/** Durées affichées, dans l'ordre de la section « retention » de config.json. */
const POLICY_ROWS: { key: keyof RetentionPolicy; label: string }[] = [
  { key: 'eventDays', label: 'storage.events' },
  { key: 'snapshotDays', label: 'storage.snapshots' },
  { key: 'runDays', label: 'storage.runs' },
  { key: 'acknowledgedAlertDays', label: 'storage.alerts' },
  { key: 'digestDays', label: 'storage.digests' },
  { key: 'reliabilityDays', label: 'storage.reliability' },
];

/** Stockage (D30) : durées de conservation effectives, contenu de la base, dernière et prochaine purge. */
@Component({
  selector: 'app-storage-panel',
  imports: [TranslatePipe],
  templateUrl: './storage-panel.html',
  styleUrls: ['../../shared/page.scss', './health.scss'],
})
export class StoragePanel {
  private readonly api = inject(HealthApi);
  protected readonly i18n = inject(I18nService);

  protected readonly rows = POLICY_ROWS;
  protected readonly info = signal<StorageInfo | null>(null);

  constructor() {
    this.api.storage().subscribe({ next: (info) => this.info.set(info), error: () => this.info.set(null) });
  }

  protected days(count: number): string {
    return this.i18n.t('storage.days', { count: this.i18n.number(count) });
  }

  protected deletedLine(deleted: Record<string, number>): string {
    return Object.entries(deleted)
      .filter(([, count]) => count > 0)
      .map(([name, count]) => `${this.i18n.t('storage.kind.' + name)} ${this.i18n.number(count)}`)
      .join(' · ');
  }
}
