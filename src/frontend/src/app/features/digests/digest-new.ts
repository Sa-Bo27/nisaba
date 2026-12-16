import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { RepositoriesApi } from '../repositories/repositories.api';
import { RepositorySummary } from '../repositories/repository.models';
import { bytesLabel, statisticsLine } from './digest-format';
import { DigestDraftRequest, DigestJob, DigestPreview, DigestStepState } from './digest.models';
import { DigestsApi } from './digests.api';

/** 'original' : période exacte d'un rapport existant (rapport refait dans une autre langue). */
type Preset = 7 | 14 | 30 | 'custom' | 'original';

/**
 * Nouveau rapport : période et dépôts, puis aperçu exact de ce qui sera envoyé au modèle local (consentement),
 * puis génération en arrière-plan avec suivi par dépôt. Rien n'est envoyé avant le clic sur « Générer ».
 */
@Component({
  selector: 'app-digest-new',
  imports: [FormsModule, TranslatePipe],
  templateUrl: './digest-new.html',
  // page.scss : styles communs des panneaux et des champs (les styles d'un composant sont isolés).
  styleUrls: ['../../shared/page.scss', './digest-new.scss'],
})
export class DigestNew {
  private readonly api = inject(DigestsApi);
  private readonly repositoriesApi = inject(RepositoriesApi);
  protected readonly i18n = inject(I18nService);

  readonly model = input.required<string>();
  readonly preselected = input<number | null>(null);
  readonly initial = input<DigestDraftRequest | null>(null);
  readonly created = output<number>();

  protected readonly presets = computed<Preset[]>(() => (this.initial() ? ['original', 7, 14, 30, 'custom'] : [7, 14, 30, 'custom']));
  protected readonly preset = signal<Preset>(7);
  protected readonly customFrom = signal(this.isoDate(-7));
  protected readonly customTo = signal(this.isoDate(0));
  protected readonly includeCode = signal(false);
  protected readonly language = signal<'fr' | 'en'>(this.i18n.language());
  /** Noms dans leur propre langue : reconnaissables quelle que soit la langue de l'interface. */
  protected readonly languages = [
    { value: 'fr' as const, label: 'Français' },
    { value: 'en' as const, label: 'English' },
  ];

  protected readonly repositories = signal<RepositorySummary[] | null>(null);
  protected readonly selected = signal<ReadonlySet<number>>(new Set());

  protected readonly preview = signal<DigestPreview | null>(null);
  protected readonly job = signal<DigestJob | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly canPreview = computed(() => this.selected().size > 0 && this.periodError() === null && !this.busy() && !this.running());
  protected readonly running = computed(() => {
    const state = this.job()?.state;
    return state === 'Queued' || state === 'Running';
  });

  protected readonly periodError = computed(() => {
    if (this.preset() !== 'custom') return null;
    const { from, to } = this.period();
    if (!(to > from)) return 'reports.periodInvalid';
    return to.getTime() - from.getTime() > 90 * 86_400_000 ? 'reports.periodTooLong' : null;
  });

  private timer: ReturnType<typeof setInterval> | null = null;

  constructor() {
    this.repositoriesApi.repositories().subscribe({
      next: (list) => {
        this.repositories.set(list);
        const known = new Set(list.map((r) => r.id));
        const initial = this.initial();
        const preselected = initial ? initial.repositoryIds : this.preselected() !== null ? [this.preselected()!] : [];
        this.selected.set(new Set(preselected.filter((id) => known.has(id))));
        if (initial) {
          this.preset.set('original');
          this.includeCode.set(initial.includeCode);
          this.language.set(initial.language);
        }
      },
      error: () => this.repositories.set([]),
    });
    inject(DestroyRef).onDestroy(() => this.stopPolling());
  }

  protected toggle(id: number): void {
    this.selected.update((set) => {
      const next = new Set(set);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
    this.preview.set(null);
  }

  protected selectAll(): void {
    this.selected.set(new Set((this.repositories() ?? []).map((r) => r.id)));
    this.preview.set(null);
  }

  /** Toute modification du formulaire invalide l'aperçu : il doit correspondre exactement à l'envoi. */
  protected changed(): void {
    this.preview.set(null);
    this.error.set(null);
  }

  protected loadPreview(): void {
    const { from, to } = this.period();
    this.busy.set(true);
    this.error.set(null);
    this.api
      .preview({
        from: from.toISOString(),
        to: to.toISOString(),
        repositoryIds: [...this.selected()],
        includeCode: this.includeCode(),
        language: this.language(),
      })
      .subscribe({
        next: (preview) => {
          this.preview.set(preview);
          this.busy.set(false);
        },
        error: (e: HttpErrorResponse) => this.fail(e),
      });
  }

  protected generate(): void {
    const preview = this.preview();
    if (!preview) return;
    this.busy.set(true);
    this.error.set(null);
    this.api.generate(preview.id).subscribe({
      next: (job) => {
        this.busy.set(false);
        this.preview.set(null);
        this.job.set(job);
        this.startPolling(job.id);
      },
      error: (e: HttpErrorResponse) => {
        this.fail(e);
        if (e.status === 410) this.preview.set(null);
      },
    });
  }

  protected cancel(): void {
    const job = this.job();
    if (job) {
      this.api.cancel(job.id).subscribe({ complete: () => this.poll(job.id), error: () => this.poll(job.id) });
    }
  }

  protected reset(): void {
    this.job.set(null);
    this.error.set(null);
  }

  protected stepState(state: DigestStepState): string {
    return 'reports.step.' + state;
  }

  protected stepName(name: string, repositoryId: number | null): string {
    return repositoryId === null ? this.i18n.t('reports.overviewStep') : name;
  }

  protected stats = (s: PreviewStats) => statisticsLine(this.i18n, s);
  protected bytes = (b: number) => bytesLabel(this.i18n, b);

  protected presetLabel(option: Preset): string {
    if (option === 'original') return this.i18n.t('reports.originalPeriod');
    if (option === 'custom') return this.i18n.t('reports.custom');
    return this.i18n.t('reports.lastDays', { days: option });
  }

  private period(): { from: Date; to: Date } {
    const preset = this.preset();
    const initial = this.initial();
    if (preset === 'original' && initial) {
      return { from: new Date(initial.from), to: new Date(initial.to) };
    }
    if (preset === 'custom') {
      const from = new Date(`${this.customFrom()}T00:00:00`);
      const to = new Date(`${this.customTo()}T00:00:00`);
      to.setDate(to.getDate() + 1); // fin incluse : jusqu'à minuit le jour choisi
      return { from, to };
    }
    const days = typeof preset === 'number' ? preset : 7;
    const to = new Date();
    return { from: new Date(to.getTime() - days * 86_400_000), to };
  }

  private startPolling(jobId: string): void {
    this.stopPolling();
    this.timer = setInterval(() => this.poll(jobId), 1500);
  }

  private stopPolling(): void {
    if (this.timer !== null) {
      clearInterval(this.timer);
      this.timer = null;
    }
  }

  private poll(jobId: string): void {
    this.api.job(jobId).subscribe({
      next: (job) => {
        this.job.set(job);
        if (job.state === 'Succeeded' && job.digestId !== null) {
          this.stopPolling();
          this.created.emit(job.digestId);
        } else if (job.state === 'Failed' || job.state === 'Cancelled') {
          this.stopPolling();
        }
      },
      error: () => {
        this.stopPolling();
        this.error.set(this.i18n.t('reports.jobLost'));
      },
    });
  }

  private fail(e: HttpErrorResponse): void {
    this.busy.set(false);
    const problem = e.error as { detail?: string; errors?: Record<string, string[]> } | null;
    const details = problem?.errors ? Object.values(problem.errors).flat().join(' ') : problem?.detail;
    this.error.set(details || this.i18n.t('reports.requestFailed'));
  }

  private isoDate(offsetDays: number): string {
    const date = new Date(Date.now() + offsetDays * 86_400_000);
    const pad = (n: number) => String(n).padStart(2, '0');
    return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
  }
}

type PreviewStats = Parameters<typeof statisticsLine>[1];
