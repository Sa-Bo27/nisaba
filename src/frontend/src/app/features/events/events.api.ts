import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { EventPage, EventQuery } from './event.models';

/** Historique des événements, filtrable et paginé. */
@Injectable({ providedIn: 'root' })
export class EventsApi {
  private readonly http = inject(HttpClient);

  events(query: EventQuery = {}): Observable<EventPage> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value === undefined || value === null || value === '' || (Array.isArray(value) && value.length === 0)) {
        continue;
      }
      params = params.set(key, Array.isArray(value) ? value.join(',') : String(value));
    }
    return this.http.get<EventPage>('/api/events', { params });
  }
}
