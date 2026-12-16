import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { I18nService } from '../../core/i18n/i18n.service';
import { ReliabilityReport } from './health.models';
import { ReliabilityPanel, sparkline } from './reliability-panel';

const report: ReliabilityReport = {
  sinceUtc: '2026-11-03T00:00:00Z',
  untilUtc: '2026-11-10T00:00:00Z',
  sessions: {
    starts: 4,
    unclean: 3,
    medianSessionHours: 8,
    lastUncleanUtc: '2026-11-09T18:00:00Z',
    currentVersion: '1.0.0',
    runningSinceUtc: '2026-11-10T08:00:00Z',
  },
  cycles: { runs: 100, p50Ms: 120, p95Ms: 400, maxMs: 900, failedRate: 0.02, partialRate: 0.1, excludedFromDurations: 0 },
  repositories: [
    { repositoryId: 2, name: 'beta', probes: 50, failures: 30, timedOut: 5, failureRate: 0.6, averageMs: 1500, maxMs: 30000, longestFailingHours: 3, lastSuccessHourUtc: '2026-11-09T10:00:00Z' },
    { repositoryId: 1, name: 'alpha', probes: 50, failures: 0, timedOut: 0, failureRate: 0, averageMs: 80, maxMs: 200, longestFailingHours: 0, lastSuccessHourUtc: '2026-11-10T09:00:00Z' },
  ],
  storage: {
    samples: [
      { date: '2026-11-08', databaseBytes: 1_000_000, snapshots: 1, events: 1, runs: 1 },
      { date: '2026-11-09', databaseBytes: 1_500_000, snapshots: 1, events: 1, runs: 1 },
    ],
    currentBytes: 1_500_000,
    growthBytesPerDay: 500_000,
  },
  versions: [{ fromVersion: '0.5.0', toVersion: '1.0.0', atUtc: '2026-11-10T08:00:00Z' }],
  attention: [
    { code: 'uncleanShutdowns', values: { count: 3 } },
    { code: 'unreliableRepository', values: { repository: 'beta', rate: 0.6 } },
  ],
};

describe('ReliabilityPanel', () => {
  it('affiche sessions, dépôts fragiles, versions et points d’attention traduits', async () => {
    TestBed.configureTestingModule({ imports: [ReliabilityPanel], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).use('fr');
    const fixture = TestBed.createComponent(ReliabilityPanel);
    fixture.detectChanges();

    http.expectOne('/api/reliability?days=7').flush(report);
    await fixture.whenStable();
    fixture.detectChanges();
    const text = (fixture.nativeElement as HTMLElement).textContent!;

    expect(text).toContain('Arrêts non propres');
    expect(text).toContain('1.0.0');
    expect(text).toContain('0.5.0 → 1.0.0');
    expect(text).toContain('3 arrêt(s) non propre(s)');
    expect(text).toMatch(/beta : 60\s?%/);
    expect(fixture.nativeElement.querySelector('.tile.warn')).not.toBeNull();
    expect(fixture.nativeElement.querySelector('.sparkline path')).not.toBeNull();

    // Changement de période : nouvelle requête sur 30 jours.
    (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLButtonElement>('[role=radio]')[1].click();
    fixture.detectChanges();
    http.expectOne('/api/reliability?days=30').flush(report);
    http.verify();
  });

  it('ne trace la courbe qu’à partir de deux relevés', () => {
    expect(sparkline([])).toBeNull();
    expect(sparkline(report.storage.samples.slice(0, 1))).toBeNull();
    expect(sparkline(report.storage.samples)).toBe('M0.0,56.0 L300.0,4.0');
  });
});
