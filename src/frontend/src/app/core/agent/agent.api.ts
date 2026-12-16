import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { StatusResponse } from './agent.models';

/** État de l'agent : version, dernier cycle, base, alertes ouvertes. */
@Injectable({ providedIn: 'root' })
export class AgentApi {
  private readonly http = inject(HttpClient);

  status(): Observable<StatusResponse> {
    return this.http.get<StatusResponse>('/api/status');
  }
}
