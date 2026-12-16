import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AlertPage, AlertQuery, AlertSummary, RuleSet } from './alert.models';

/** En-tête exigé par l'agent pour toute écriture (protection contre les requêtes intersites). */
const WRITE_HEADERS = { 'X-Change-Intelligence': '1' };

/** Alertes des règles : liste, résumé, règles actives et acquittement (seules écritures de l'API). */
@Injectable({ providedIn: 'root' })
export class AlertsApi {
  private readonly http = inject(HttpClient);

  alerts(query: AlertQuery = {}): Observable<AlertPage> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== null && value !== '') {
        params = params.set(key, String(value));
      }
    }
    return this.http.get<AlertPage>('/api/alerts', { params });
  }

  alertSummary(): Observable<AlertSummary> {
    return this.http.get<AlertSummary>('/api/alerts/summary');
  }

  rules(): Observable<RuleSet> {
    return this.http.get<RuleSet>('/api/rules');
  }

  acknowledgeAlert(id: number): Observable<void> {
    return this.http.post<void>(`/api/alerts/${id}/acknowledge`, null, { headers: WRITE_HEADERS });
  }

  acknowledgeAllAlerts(repositoryId?: number): Observable<{ acknowledged: number }> {
    const params = repositoryId === undefined ? undefined : { repositoryId };
    return this.http.post<{ acknowledged: number }>('/api/alerts/acknowledge-all', null, { headers: WRITE_HEADERS, params });
  }
}
