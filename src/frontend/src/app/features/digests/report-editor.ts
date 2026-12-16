import { HttpErrorResponse } from '@angular/common/http';
import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { Observable, of, switchMap } from 'rxjs';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { periodLabel, statisticsLine } from './digest-format';
import { DigestJob, DigestPreview, DigestRecord, DigestStatistics, RecipientSuggestion, isValidEmail, linesToItems } from './digest.models';
import { DigestsApi } from './digests.api';
import { RecipientInput } from './recipient-input';

/** Réessai en cours du résumé d'un dépôt : aperçu à valider, puis génération suivie. */
interface RetryState {
  repositoryId: number;
  preview: DigestPreview | null;
  job: DigestJob | null;
  error: string | null;
}

interface EditableSection {
  repositoryId: number;
  repositoryName: string;
  summary: string;
  highlights: string;
  attention: string;
  statistics: DigestStatistics;
  generated: boolean;
}

/**
 * Relecture d'un rapport : l'utilisateur corrige le texte rédigé par le modèle, choisit les destinataires,
 * puis l'agent crée un brouillon d'email ouvert dans le client mail. L'envoi reste fait par l'utilisateur.
 */
@Component({
  selector: 'app-report-editor',
  imports: [FormsModule, TranslatePipe, RouterLink, RecipientInput],
  templateUrl: './report-editor.html',
  styleUrls: ['../../shared/page.scss', './report-editor.scss'],
})
export class ReportEditor {
  private readonly api = inject(DigestsApi);
  private readonly router = inject(Router);
  private readonly agent = inject(AgentStatusService);
  protected readonly i18n = inject(I18nService);
  private readonly id = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly digest = signal<DigestRecord | null>(null);
  protected readonly notFound = signal(false);
  protected readonly subject = signal('');
  protected readonly overview = signal('');
  protected readonly sections = signal<EditableSection[]>([]);
  private readonly saved = signal('');

  protected readonly to = signal<string[]>([]);
  protected readonly cc = signal<string[]>([]);
  protected readonly suggestions = signal<RecipientSuggestion[]>([]);

  protected readonly busy = signal(false);
  protected readonly errors = signal<string[]>([]);
  protected readonly savedAt = signal<Date | null>(null);
  protected readonly exported = signal<{ fileName: string; opened: boolean } | null>(null);
  protected readonly retry = signal<RetryState | null>(null);
  private retryTimer: ReturnType<typeof setInterval> | null = null;

  protected readonly aiEnabled = computed(() => this.agent.status()?.ai?.enabled ?? false);
  /** Langue proposée pour refaire le rapport : l'autre que celle du rapport. */
  protected readonly otherLanguage = computed<'fr' | 'en'>(() => (this.digest()?.language === 'En' ? 'fr' : 'en'));
  protected readonly retryRunning = computed(() => {
    const state = this.retry()?.job?.state;
    return state === 'Queued' || state === 'Running';
  });

  protected readonly dirty = computed(() => this.snapshot() !== this.saved());
  protected readonly recipientsValid = computed(
    () => this.to().length > 0 && [...this.to(), ...this.cc()].every(isValidEmail) && this.to().length + this.cc().length <= 50,
  );

  constructor() {
    this.api.digest(this.id).subscribe({
      next: (digest) => {
        this.apply(digest);
        this.api.recipients(digest.repositoryIds).subscribe({ next: (list) => this.suggestions.set(list), error: () => undefined });
      },
      error: () => this.notFound.set(true),
    });
    inject(DestroyRef).onDestroy(() => this.stopRetryPolling());
  }

  /** Refait le rapport dans l'autre langue : nouveau rapport (le présent reste dans l'historique), avec aperçu à valider. */
  protected regenerate(): void {
    const digest = this.digest();
    if (!digest) return;
    this.router.navigate(['/reports'], {
      queryParams: {
        from: digest.period.fromUtc,
        to: digest.period.toUtc,
        repositoryIds: digest.repositoryIds.join(','),
        includeCode: digest.includedCode,
        language: this.otherLanguage(),
      },
    });
  }

  /** Réessai d'un dépôt : enregistre d'abord la relecture, puis demande l'aperçu (même texte que pour le rapport). */
  protected startRetry(repositoryId: number): void {
    this.retry.set({ repositoryId, preview: null, job: null, error: null });
    this.persist()
      .pipe(switchMap((ok) => (ok ? this.api.retryPreview(this.id, repositoryId) : of(null))))
      .subscribe({
        next: (preview) => {
          this.busy.set(false);
          if (preview) this.retry.update((r) => (r ? { ...r, preview } : r));
          else this.retry.set(null);
        },
        error: (e: HttpErrorResponse) => {
          this.busy.set(false);
          this.retry.update((r) => (r ? { ...r, error: this.problem(e) } : r));
        },
      });
  }

  protected confirmRetry(): void {
    const current = this.retry();
    if (!current?.preview) return;
    this.api.generate(current.preview.id).subscribe({
      next: (job) => {
        this.retry.set({ ...current, job, error: null });
        this.stopRetryPolling();
        this.retryTimer = setInterval(() => this.pollRetry(job.id), 1500);
      },
      error: (e: HttpErrorResponse) => this.retry.set({ ...current, preview: e.status === 410 ? null : current.preview, error: this.problem(e) }),
    });
  }

  protected cancelRetry(): void {
    const job = this.retry()?.job;
    if (job && this.retryRunning()) {
      this.api.cancel(job.id).subscribe({ error: () => undefined });
    }
    this.stopRetryPolling();
    this.retry.set(null);
  }

  private pollRetry(jobId: string): void {
    this.api.job(jobId).subscribe({
      next: (job) => {
        this.retry.update((r) => (r ? { ...r, job } : r));
        if (job.state === 'Succeeded') {
          this.stopRetryPolling();
          // Seule la section réessayée a changé côté serveur ; la relecture a été enregistrée avant le réessai.
          this.api.digest(this.id).subscribe({ next: (digest) => { this.apply(digest); this.retry.set(null); } });
        } else if (job.state === 'Failed' || job.state === 'Cancelled') {
          this.stopRetryPolling();
          this.retry.update((r) => (r ? { ...r, error: job.error ?? this.i18n.t('reports.job.' + job.state) } : r));
        }
      },
      error: () => {
        this.stopRetryPolling();
        this.retry.update((r) => (r ? { ...r, error: this.i18n.t('reports.jobLost') } : r));
      },
    });
  }

  private stopRetryPolling(): void {
    if (this.retryTimer !== null) {
      clearInterval(this.retryTimer);
      this.retryTimer = null;
    }
  }

  protected updateSection(index: number, field: 'summary' | 'highlights' | 'attention', value: string): void {
    this.sections.update((list) => list.map((s, i) => (i === index ? { ...s, [field]: value } : s)));
    this.exported.set(null);
  }

  protected stats(s: DigestStatistics): string {
    return statisticsLine(this.i18n, s);
  }

  protected period(): string {
    const digest = this.digest();
    return digest ? periodLabel(this.i18n, digest.period) : '';
  }

  protected items(text: string): string[] {
    return linesToItems(text);
  }

  protected paragraphs(text: string): string[] {
    return text.split(/\n{2,}/).map((p) => p.trim()).filter((p) => p.length > 0);
  }

  protected save(): void {
    this.persist().subscribe();
  }

  /** Enregistre d'abord les corrections, puis crée le brouillon d'email à partir du texte enregistré. */
  protected exportEmail(): void {
    this.persist()
      .pipe(switchMap((ok) => (ok ? this.api.exportEmail(this.id, this.to(), this.cc()) : of(null))))
      .subscribe({
        next: (result) => {
          this.busy.set(false);
          if (result) {
            this.exported.set(result);
            this.api.digest(this.id).subscribe({ next: (digest) => this.digest.set(digest) });
            this.api.recipients(this.digest()?.repositoryIds ?? []).subscribe({ next: (list) => this.suggestions.set(list) });
          }
        },
        error: (e: HttpErrorResponse) => this.fail(e),
      });
  }

  protected forget(suggestion: RecipientSuggestion): void {
    this.api.forgetRecipient(suggestion.id).subscribe({
      complete: () => this.suggestions.update((list) => list.filter((s) => s.id !== suggestion.id)),
      error: () => undefined,
    });
  }

  protected remove(): void {
    if (!confirm(this.i18n.t('reports.deleteConfirm'))) return;
    this.api.remove(this.id).subscribe({ complete: () => this.router.navigate(['/reports']), error: () => undefined });
  }

  protected emlUrl(fileName: string): string {
    return this.api.emlUrl(this.id, fileName);
  }

  private persist(): Observable<boolean> {
    this.errors.set([]);
    this.busy.set(true);
    if (!this.dirty()) {
      return of(true);
    }
    return new Observable<boolean>((subscriber) => {
      this.api
        .save(
          this.id,
          this.subject(),
          this.overview(),
          this.sections().map((s) => ({
            repositoryId: s.repositoryId,
            summary: s.summary,
            highlights: linesToItems(s.highlights),
            attention: linesToItems(s.attention),
          })),
        )
        .subscribe({
          next: (digest) => {
            this.apply(digest);
            this.savedAt.set(new Date());
            this.busy.set(false);
            subscriber.next(true);
            subscriber.complete();
          },
          error: (e: HttpErrorResponse) => {
            this.fail(e);
            subscriber.next(false);
            subscriber.complete();
          },
        });
    });
  }

  private apply(digest: DigestRecord): void {
    this.digest.set(digest);
    const draft = digest.draft;
    this.subject.set(draft?.subject ?? '');
    this.overview.set(draft?.overview ?? '');
    this.sections.set(
      (draft?.sections ?? []).map((s) => ({
        repositoryId: s.repositoryId,
        repositoryName: s.repositoryName,
        summary: s.summary,
        highlights: s.highlights.join('\n'),
        attention: s.attention.join('\n'),
        statistics: s.statistics,
        generated: s.generated,
      })),
    );
    this.saved.set(this.snapshot());
  }

  private snapshot(): string {
    return JSON.stringify([
      this.subject().trim(),
      this.overview().trim(),
      this.sections().map((s) => [s.summary.trim(), linesToItems(s.highlights), linesToItems(s.attention)]),
    ]);
  }

  private fail(e: HttpErrorResponse): void {
    this.busy.set(false);
    const problem = e.error as { detail?: string; errors?: Record<string, string[]> } | null;
    const messages = problem?.errors ? Object.values(problem.errors).flat() : [problem?.detail ?? this.i18n.t('reports.requestFailed')];
    this.errors.set(messages);
  }

  private problem(e: HttpErrorResponse): string {
    const problem = e.error as { detail?: string; errors?: Record<string, string[]> } | null;
    return (problem?.errors ? Object.values(problem.errors).flat().join(' ') : problem?.detail) || this.i18n.t('reports.requestFailed');
  }
}
