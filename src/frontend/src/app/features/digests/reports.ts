import { Component, computed, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { DigestNew } from './digest-new';
import { periodLabel } from './digest-format';
import { AiStatus, DigestDraftRequest, DigestListItem, DigestPeriod } from './digest.models';
import { DigestsApi } from './digests.api';

/** Rapports d'activité : nouveau rapport (si l'IA locale est activée) et historique des rapports. */
@Component({
  selector: 'app-reports',
  imports: [TranslatePipe, RouterLink, DigestNew],
  templateUrl: './reports.html',
  styleUrls: ['../../shared/page.scss', './reports.scss'],
})
export class Reports {
  private readonly api = inject(DigestsApi);
  private readonly router = inject(Router);
  private readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);

  protected readonly digests = signal<DigestListItem[] | null>(null);
  protected readonly ai = signal<AiStatus | null>(null);
  protected readonly preselected: number | null;
  /** Rapport à refaire (depuis l'éditeur) : période exacte, dépôts, code, langue. */
  protected readonly initial: DigestDraftRequest | null;

  protected readonly enabled = computed(() => this.ai()?.enabled ?? this.agent.status()?.ai?.enabled ?? false);

  constructor() {
    const params = inject(ActivatedRoute).snapshot.queryParamMap;
    const repositoryId = Number(params.get('repositoryId'));
    this.preselected = Number.isInteger(repositoryId) && repositoryId > 0 ? repositoryId : null;
    this.initial = parseInitial(params.get('from'), params.get('to'), params.get('repositoryIds'), params.get('includeCode'), params.get('language'));
    this.api.aiStatus().subscribe({ next: (status) => this.ai.set(status), error: () => undefined });
    this.load();
  }

  protected opened(id: number): void {
    this.router.navigate(['/reports', id]);
  }

  protected period(period: DigestPeriod): string {
    return periodLabel(this.i18n, period);
  }

  private load(): void {
    this.api.digests().subscribe({ next: (list) => this.digests.set(list), error: () => this.digests.set([]) });
  }
}

/** Paramètres d'un rapport à refaire ; null s'ils sont absents ou incohérents. */
export function parseInitial(
  from: string | null,
  to: string | null,
  repositoryIds: string | null,
  includeCode: string | null,
  language: string | null,
): DigestDraftRequest | null {
  const ids = (repositoryIds ?? '').split(',').map(Number).filter((id) => Number.isInteger(id) && id > 0);
  if (!from || !to || ids.length === 0 || Number.isNaN(Date.parse(from)) || Number.isNaN(Date.parse(to)) || Date.parse(to) <= Date.parse(from)) {
    return null;
  }
  return { from, to, repositoryIds: ids, includeCode: includeCode === 'true', language: language === 'en' ? 'en' : 'fr' };
}
