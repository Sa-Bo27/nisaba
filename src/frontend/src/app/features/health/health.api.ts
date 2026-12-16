import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AgentRun } from '../../core/agent/agent.models';
import { HealthTimeline, HistoryReport, ReliabilityReport, StorageInfo } from './health.models';

/** Cycles de scan, vue Santé et rapport d'historique. */
@Injectable({ providedIn: 'root' })
export class HealthApi {
  private readonly http = inject(HttpClient);

  runs(hours = 24): Observable<AgentRun[]> {
    return this.http.get<AgentRun[]>('/api/runs', { params: { hours } });
  }

  health(hours = 24, buckets = 96): Observable<HealthTimeline> {
    return this.http.get<HealthTimeline>('/api/health', { params: { hours, buckets } });
  }

  report(hours = 24): Observable<HistoryReport> {
    return this.http.get<HistoryReport>('/api/report', { params: { hours } });
  }

  storage(): Observable<StorageInfo> {
    return this.http.get<StorageInfo>('/api/storage');
  }

  reliability(days = 7): Observable<ReliabilityReport> {
    return this.http.get<ReliabilityReport>('/api/reliability', { params: { days } });
  }
}
