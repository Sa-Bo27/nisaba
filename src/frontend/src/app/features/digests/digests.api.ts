import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import {
  AiStatus,
  DigestJob,
  DigestListItem,
  DigestPreview,
  DigestPreviewRequest,
  DigestRecord,
  EmailExportResult,
  RecipientSuggestion,
  SectionEdit,
} from './digest.models';

/** En-tête exigé par l'agent pour toute écriture (protection contre les requêtes intersites). */
const WRITE_HEADERS = { 'X-Change-Intelligence': '1' };

/** Rapports d'activité : aperçu, génération, brouillon, export vers le client mail, adresses mémorisées. */
@Injectable({ providedIn: 'root' })
export class DigestsApi {
  private readonly http = inject(HttpClient);

  aiStatus(): Observable<AiStatus> {
    return this.http.get<AiStatus>('/api/ai/status');
  }

  digests(limit = 50): Observable<DigestListItem[]> {
    return this.http.get<DigestListItem[]>('/api/digests', { params: { limit } });
  }

  digest(id: number): Observable<DigestRecord> {
    return this.http.get<DigestRecord>(`/api/digests/${id}`);
  }

  preview(request: DigestPreviewRequest): Observable<DigestPreview> {
    return this.http.post<DigestPreview>('/api/digests/preview', request, { headers: WRITE_HEADERS });
  }

  /** Aperçu du réessai d'un dépôt dont le résumé a échoué (mêmes paramètres que le rapport). */
  retryPreview(id: number, repositoryId: number): Observable<DigestPreview> {
    return this.http.post<DigestPreview>(`/api/digests/${id}/sections/${repositoryId}/retry`, null, { headers: WRITE_HEADERS });
  }

  generate(previewId: string): Observable<DigestJob> {
    return this.http.post<DigestJob>('/api/digests/jobs', { previewId }, { headers: WRITE_HEADERS });
  }

  job(jobId: string): Observable<DigestJob> {
    return this.http.get<DigestJob>(`/api/digests/jobs/${encodeURIComponent(jobId)}`);
  }

  cancel(jobId: string): Observable<void> {
    return this.http.post<void>(`/api/digests/jobs/${encodeURIComponent(jobId)}/cancel`, null, { headers: WRITE_HEADERS });
  }

  save(id: number, subject: string, overview: string, sections: SectionEdit[]): Observable<DigestRecord> {
    return this.http.put<DigestRecord>(`/api/digests/${id}`, { subject, overview, sections }, { headers: WRITE_HEADERS });
  }

  exportEmail(id: number, to: string[], cc: string[]): Observable<EmailExportResult> {
    return this.http.post<EmailExportResult>(`/api/digests/${id}/email`, { to, cc }, { headers: WRITE_HEADERS });
  }

  /** Lien de secours : téléchargement du brouillon .eml déjà créé. */
  emlUrl(id: number, fileName: string): string {
    return `/api/digests/${id}/eml/${encodeURIComponent(fileName)}`;
  }

  remove(id: number): Observable<void> {
    return this.http.delete<void>(`/api/digests/${id}`, { headers: WRITE_HEADERS });
  }

  recipients(repositoryIds: number[]): Observable<RecipientSuggestion[]> {
    return this.http.get<RecipientSuggestion[]>('/api/recipients', { params: { repositoryIds: repositoryIds.join(',') } });
  }

  forgetRecipient(id: number): Observable<void> {
    return this.http.delete<void>(`/api/recipients/${id}`, { headers: WRITE_HEADERS });
  }
}
