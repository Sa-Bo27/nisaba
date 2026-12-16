import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { alertDetail, alertTitle } from './alert-format';
import { AlertsApi } from './alerts.api';
import { I18nService } from '../../core/i18n/i18n.service';
import { AlertRecord } from './alert.models';

const alert = (rule: AlertRecord['rule'], values: Record<string, string>): AlertRecord => ({
  id: 1,
  repositoryId: 1,
  repositoryName: 'alpha',
  repositoryPath: '/repos/alpha',
  eventId: null,
  detectedAtUtc: '2026-11-01T10:00:00Z',
  rule,
  severity: 'Warning',
  key: 'k',
  values,
  acknowledgedAtUtc: null,
});

describe('alertDetail', () => {
  let i18n: I18nService;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    i18n = TestBed.inject(I18nService);
  });

  it('traduit titre et détail à partir des valeurs enregistrées par l’agent', () => {
    i18n.use('fr');
    const commit = alert('protectedBranchCommit', { branch: 'main', sha: 'abcdef0123456', subject: 'Correctif', commits: '3' });
    expect(alertTitle(commit, i18n)).toBe('Commit sur une branche protégée');
    expect(alertDetail(commit, i18n)).toBe('main · abcdef0 Correctif (+2)');

    i18n.use('en');
    const secret = alert('sensitiveFile', { file: '.env', change: 'FileModified', pattern: '.env' });
    expect(alertDetail(secret, i18n)).toBe('.env — Modified (pattern .env)');
  });

  it('les écritures portent l’en-tête de protection exigé par l’agent', () => {
    const api = TestBed.inject(AlertsApi);
    const http = TestBed.inject(HttpTestingController);

    api.acknowledgeAlert(42).subscribe();
    api.acknowledgeAllAlerts().subscribe();

    const one = http.expectOne('/api/alerts/42/acknowledge');
    const all = http.expectOne('/api/alerts/acknowledge-all');
    expect(one.request.method).toBe('POST');
    expect(one.request.headers.get('X-Change-Intelligence')).toBe('1');
    expect(all.request.headers.get('X-Change-Intelligence')).toBe('1');
    one.flush(null, { status: 204, statusText: 'No Content' });
    all.flush({ acknowledged: 0 });
    http.verify();
  });
});
