import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, convertToParamMap, provideRouter } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { StatusResponse } from '../../core/agent/agent.models';
import { I18nService } from '../../core/i18n/i18n.service';
import { DigestNew } from './digest-new';
import { DigestRecord } from './digest.models';
import { ReportEditor } from './report-editor';
import { parseInitial } from './reports';

const stats = { commits: 1, authors: ['Alice'], files: 1, added: 1, deleted: 0, maxRisk: null, commitsTruncated: false };

describe('parseInitial', () => {
  it('lit les paramètres d’un rapport à refaire et refuse les incohérents', () => {
    expect(parseInitial('2026-11-01T00:00:00Z', '2026-11-08T00:00:00Z', '1,2', 'true', 'en')).toEqual({
      from: '2026-11-01T00:00:00Z',
      to: '2026-11-08T00:00:00Z',
      repositoryIds: [1, 2],
      includeCode: true,
      language: 'en',
    });
    expect(parseInitial(null, '2026-11-08T00:00:00Z', '1', null, null)).toBeNull();
    expect(parseInitial('2026-11-08T00:00:00Z', '2026-11-01T00:00:00Z', '1', null, null)).toBeNull();
    expect(parseInitial('2026-11-01T00:00:00Z', '2026-11-08T00:00:00Z', 'x', null, null)).toBeNull();
  });
});

describe('DigestNew avec un rapport à refaire', () => {
  it('reprend la période exacte, les dépôts, le code et la langue', async () => {
    TestBed.configureTestingModule({ imports: [DigestNew], providers: [provideHttpClient(), provideHttpClientTesting()] });
    const http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).use('fr');
    const fixture = TestBed.createComponent(DigestNew);
    fixture.componentRef.setInput('model', 'qwen2.5:latest');
    fixture.componentRef.setInput('initial', {
      from: '2026-11-01T00:00:00.000Z',
      to: '2026-11-08T00:00:00.000Z',
      repositoryIds: [2],
      includeCode: true,
      language: 'en',
    });
    fixture.detectChanges();
    http.expectOne('/api/repositories').flush([
      { id: 1, displayName: 'alpha', path: '/a' },
      { id: 2, displayName: 'beta', path: '/b' },
    ]);
    await fixture.whenStable();
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('[role=radio][aria-checked=true]')!.textContent).toContain('Période du rapport d’origine');
    element.querySelector<HTMLButtonElement>('.actions .primary')!.click();

    const request = http.expectOne('/api/digests/preview').request.body;
    expect(request).toEqual({
      from: '2026-11-01T00:00:00.000Z',
      to: '2026-11-08T00:00:00.000Z',
      repositoryIds: [2],
      includeCode: true,
      language: 'en',
    });
  });
});

describe('ReportEditor : réessai et nouvelle langue', () => {
  let http: HttpTestingController;

  const digest: DigestRecord = {
    id: 5,
    createdAtUtc: '2026-11-08T10:00:00Z',
    period: { fromUtc: '2026-11-01T00:00:00Z', toUtc: '2026-11-08T00:00:00Z' },
    repositoryIds: [1, 2],
    language: 'Fr',
    model: 'qwen2.5:latest',
    includedCode: false,
    promptHash: 'h',
    promptBytes: 100,
    status: 'Draft',
    draft: {
      subject: 'Activité',
      overview: '',
      sections: [
        { repositoryId: 1, repositoryName: 'alpha', summary: 'OK', highlights: [], attention: [], statistics: stats, generated: true },
        { repositoryId: 2, repositoryName: 'beta', summary: 'Résumé indisponible', highlights: [], attention: [], statistics: stats, generated: false },
      ],
    },
    error: null,
    durationMs: 1000,
    editedAtUtc: null,
    exportedAtUtc: null,
    recipientCount: 0,
    steps: [],
  };

  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    TestBed.configureTestingModule({
      imports: [ReportEditor],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { snapshot: { paramMap: convertToParamMap({ id: '5' }) } } },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).use('fr');
    TestBed.inject(AgentStatusService).status.set({ ai: { enabled: true, model: 'qwen2.5:latest' } } as StatusResponse);
  });

  afterEach(() => vi.useRealTimers());

  async function render() {
    const fixture = TestBed.createComponent(ReportEditor);
    fixture.detectChanges();
    http.expectOne('/api/digests/5').flush(digest);
    http.expectOne((r) => r.url === '/api/recipients').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('réessaie un dépôt en échec après avoir montré le texte exact', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    const retryButton = [...element.querySelectorAll<HTMLButtonElement>('.unavailable button')];
    expect(retryButton).toHaveLength(1); // seule la section en échec propose un réessai
    retryButton[0].click();

    const preview = http.expectOne((r) => r.method === 'POST' && r.url === '/api/digests/5/sections/2/retry');
    expect(preview.request.headers.get('X-Change-Intelligence')).toBe('1');
    preview.flush({
      id: 'p2',
      model: 'qwen2.5:latest',
      repositories: [{ repositoryId: 2, repositoryName: 'beta', text: '<<<DATA\nbeta\nDATA>>>', statistics: stats, excluded: [], codeBytes: 0, codeUnavailable: false }],
      emptyRepositories: [],
      request: { includeCode: false },
      totalBytes: 10,
      overviewPlanned: false,
      retry: { digestId: 5, repositoryId: 2 },
    });
    fixture.detectChanges();
    expect(element.querySelector('.retry pre')!.textContent).toContain('beta');

    element.querySelector<HTMLButtonElement>('.retry .primary')!.click();
    http.expectOne((r) => r.method === 'POST' && r.url === '/api/digests/jobs').flush({ id: 'j2', state: 'Queued', steps: [], digestId: null, error: null });
    vi.advanceTimersByTime(1500);
    http.expectOne('/api/digests/jobs/j2').flush({ id: 'j2', state: 'Succeeded', steps: [], digestId: 5, error: null });
    const updated = { ...digest, draft: { ...digest.draft!, sections: [digest.draft!.sections[0], { ...digest.draft!.sections[1], summary: 'Résumé de beta', generated: true }] } };
    http.expectOne('/api/digests/5').flush(updated);
    fixture.detectChanges();
    await fixture.whenStable(); // ngModel met à jour les champs de façon asynchrone
    fixture.detectChanges();

    expect(element.querySelector('.retry')).toBeNull();
    expect(element.querySelectorAll('.unavailable')).toHaveLength(0);
    expect((element.querySelectorAll<HTMLTextAreaElement>('fieldset textarea')[3]).value).toBe('Résumé de beta');
  });

  it('refait le rapport dans l’autre langue avec les mêmes paramètres', async () => {
    const fixture = await render();
    const router = TestBed.inject(Router);
    const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const button = (fixture.nativeElement as HTMLElement).querySelector<HTMLButtonElement>('.header-actions button')!;
    expect(button.textContent).toContain('Refaire en anglais');
    button.click();

    expect(navigate).toHaveBeenCalledWith(['/reports'], {
      queryParams: { from: '2026-11-01T00:00:00Z', to: '2026-11-08T00:00:00Z', repositoryIds: '1,2', includeCode: false, language: 'en' },
    });
  });
});
