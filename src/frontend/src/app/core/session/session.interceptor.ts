import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { SessionService } from './session.service';

/** Session expirée (401) ou agent arrêté (erreur réseau) : l'interface bascule sur l'écran adapté. */
export const sessionInterceptor: HttpInterceptorFn = (request, next) => {
  const session = inject(SessionService);
  return next(request).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && !request.url.endsWith('/api/session')) {
        if (error.status === 401) {
          session.markLocked();
        } else if (error.status === 0 || error.status === 502 || error.status === 504) {
          session.markOffline();
        }
      }
      return throwError(() => error);
    }),
  );
};
