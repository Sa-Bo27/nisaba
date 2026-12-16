import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

/** Ce qui ouvre une session : le code de --open, ou le jeton maître. */
export type SessionCredential = { code: string } | { token: string };

/** Ouverture et fermeture de la session de l'interface (même origine : le cookie de session suit automatiquement). */
@Injectable({ providedIn: 'root' })
export class SessionApi {
  private readonly http = inject(HttpClient);

  /** Code à usage unique de --open, ou jeton (liens du tableau de bord Aspire en développement). */
  openSession(credential: SessionCredential): Observable<void> {
    return this.http.post<void>('/api/session', credential);
  }

  closeSession(): Observable<void> {
    return this.http.delete<void>('/api/session');
  }
}
