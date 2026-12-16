import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { StorageInfo } from './health.models';
import { StoragePanel } from './storage-panel';

const info: StorageInfo = {
  policy: { eventDays: 365, snapshotDays: 30, runDays: 30, acknowledgedAlertDays: 180, digestDays: 90, reliabilityDays: 90 },
  logDays: 14,
  tables: [
    { table: 'ChangeEvent', rows: 1200 },
    { table: 'AgentRun', rows: 4300 },
  ],
  volumes: { databaseBytes: 2_000_000, logBytes: 500_000, logFiles: 3, lastResourceLine: null },
  lastPurge: { atUtc: '2026-11-10T12:00:00Z', durationMs: 40, deleted: { events: 12, snapshots: 0, runs: 4300 }, failed: false, total: 4312 },
  nextPurgeUtc: '2026-11-11T12:00:00Z',
};

describe('StoragePanel', () => {
  it('affiche les durées effectives, le contenu de la base et la dernière purge', async () => {
    TestBed.configureTestingModule({ imports: [StoragePanel], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).use('fr');
    const fixture = TestBed.createComponent(StoragePanel);
    fixture.detectChanges();

    http.expectOne('/api/storage').flush(info);
    await fixture.whenStable();
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

    expect(text).toMatch(/Événements\s*365 jours/);
    expect(text).toMatch(/Logs\s*14 jours/);
    expect(text).toContain('ChangeEvent');
    expect(text).toMatch(/4\s?312 ligne\(s\) supprimée\(s\)/);
    expect(text).toMatch(/événements 12 · cycles 4\s?300/);
    expect(text).not.toContain('états 0');
    http.verify();
  });
});
