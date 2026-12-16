import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { EventsApi } from './events.api';

describe('EventsApi.events', () => {
  let api: EventsApi;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(EventsApi);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('sérialise les filtres renseignés et omet les vides', () => {
    api.events({ repositoryId: 3, types: ['NewCommit', 'FileAdded'], search: 'app', before: 42, limit: 100, since: undefined }).subscribe();

    const request = http.expectOne((r) => r.url === '/api/events');
    expect(request.request.params.keys().sort()).toEqual(['before', 'limit', 'repositoryId', 'search', 'types']);
    expect(request.request.params.get('types')).toBe('NewCommit,FileAdded');
    request.flush({ items: [], nextBefore: null });
  });

  it('n’envoie aucun paramètre sans filtre', () => {
    api.events({ types: [], search: '' }).subscribe();

    const request = http.expectOne('/api/events');
    expect(request.request.params.keys()).toEqual([]);
    request.flush({ items: [], nextBefore: null });
  });
});
