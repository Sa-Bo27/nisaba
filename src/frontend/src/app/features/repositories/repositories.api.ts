import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { RepositoryDetail, RepositorySummary } from './repository.models';

/** Dépôts connus de l'agent et leur dernier état. */
@Injectable({ providedIn: 'root' })
export class RepositoriesApi {
  private readonly http = inject(HttpClient);

  repositories(): Observable<RepositorySummary[]> {
    return this.http.get<RepositorySummary[]>('/api/repositories');
  }

  repository(id: number): Observable<RepositoryDetail> {
    return this.http.get<RepositoryDetail>(`/api/repositories/${id}`);
  }
}
