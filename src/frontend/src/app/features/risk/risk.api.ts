import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { RiskProfileResponse } from './risk.models';

/** Paramètres de l'analyse de risque, en lecture seule. */
@Injectable({ providedIn: 'root' })
export class RiskApi {
  private readonly http = inject(HttpClient);

  riskProfile(): Observable<RiskProfileResponse> {
    return this.http.get<RiskProfileResponse>('/api/risk-profile');
  }
}
