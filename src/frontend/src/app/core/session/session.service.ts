import { HttpErrorResponse } from '@angular/common/http';
import { DOCUMENT, Injectable, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { AgentApi } from '../agent/agent.api';
import { SessionApi, SessionCredential } from './session.api';

/**
 * checking : vérification en cours ; ready : session ouverte ;
 * locked : jeton absent ou invalide (ouvrir via --open) ; offline : agent injoignable.
 */
export type SessionState = 'checking' | 'ready' | 'locked' | 'offline';

/**
 * Ouvre la session : `--open` place un code à usage unique dans le fragment d'URL (#code=…), jamais
 * envoyé au serveur avec la page. Il est échangé contre un cookie de session HttpOnly, puis retiré de
 * l'adresse et de l'historique. `#token=…` (jeton maître) reste accepté pour les liens d'Aspire.
 */
@Injectable({ providedIn: 'root' })
export class SessionService {
  private readonly agentApi = inject(AgentApi);
  private readonly sessionApi = inject(SessionApi);
  private readonly document = inject(DOCUMENT);

  readonly state = signal<SessionState>('checking');

  async initialize(): Promise<void> {
    const credential = this.takeCredentialFromFragment();
    if (credential) {
      try {
        await firstValueFrom(this.sessionApi.openSession(credential));
      } catch {
        // Code périmé ou déjà utilisé : la vérification ci-dessous conclura à « locked »,
        // sauf si une session encore valide existe déjà dans ce navigateur.
      }
    }

    await this.verify();
  }

  /** Revérifie la session (après un 401, ou sur demande de l'utilisateur). */
  async verify(): Promise<void> {
    try {
      await firstValueFrom(this.agentApi.status());
      this.state.set('ready');
    } catch (error) {
      this.state.set(error instanceof HttpErrorResponse && error.status === 401 ? 'locked' : 'offline');
    }
  }

  markLocked(): void {
    this.state.set('locked');
  }

  markOffline(): void {
    if (this.state() === 'ready') {
      this.state.set('offline');
    }
  }

  private takeCredentialFromFragment(): SessionCredential | null {
    const location = this.document.location;
    const match = /(?:^#|&)(code|token)=([^&]+)/.exec(location.hash);
    if (!match) {
      return null;
    }

    // Retire le code de la barre d'adresse et de l'historique de navigation.
    this.document.defaultView?.history.replaceState(null, '', location.pathname + location.search);
    const value = decodeURIComponent(match[2]);
    return match[1] === 'code' ? { code: value } : { token: value };
  }
}
