import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { DOCUMENT } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SessionService } from './session.service';

describe('SessionService', () => {
  let http: HttpTestingController;
  let session: SessionService;
  let document: Document;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    session = TestBed.inject(SessionService);
    document = TestBed.inject(DOCUMENT);
  });

  afterEach(() => {
    http.verify();
    document.defaultView?.history.replaceState(null, '', '/');
  });

  const flushMicrotasks = () => new Promise((resolve) => setTimeout(resolve));

  it('échange le jeton du fragment contre une session puis le retire de l’adresse', async () => {
    document.defaultView?.history.replaceState(null, '', '/dashboard#token=secret-123');

    const done = session.initialize();
    const login = http.expectOne('/api/session');
    expect(login.request.method).toBe('POST');
    expect(login.request.body).toEqual({ token: 'secret-123' });
    expect(document.location.hash).toBe('');
    expect(document.location.pathname).toBe('/dashboard');
    login.flush(null, { status: 204, statusText: 'No Content' });

    await flushMicrotasks();
    http.expectOne('/api/status').flush({});
    await done;

    expect(session.state()).toBe('ready');
  });

  it('échange le code à usage unique de --open contre une session', async () => {
    document.defaultView?.history.replaceState(null, '', '/#code=nonce.1700000000.signature');

    const done = session.initialize();
    const login = http.expectOne('/api/session');
    expect(login.request.body).toEqual({ code: 'nonce.1700000000.signature' });
    expect(document.location.hash).toBe('');
    login.flush(null, { status: 204, statusText: 'No Content' });

    await flushMicrotasks();
    http.expectOne('/api/status').flush({});
    await done;

    expect(session.state()).toBe('ready');
  });

  it('sans jeton valide, passe à « locked »', async () => {
    const done = session.initialize();
    http.expectOne('/api/status').flush(null, { status: 401, statusText: 'Unauthorized' });
    await done;

    expect(session.state()).toBe('locked');
  });

  it('agent injoignable : « offline »', async () => {
    const done = session.initialize();
    http.expectOne('/api/status').error(new ProgressEvent('error'));
    await done;

    expect(session.state()).toBe('offline');
  });
});
