import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { I18nService } from '../../core/i18n/i18n.service';
import { DigestNew } from './digest-new';
import { DigestPreview, DigestRecord, isValidEmail, linesToItems, splitAddresses } from './digest.models';
import { ReportEditor } from './report-editor';

const stats = { commits: 2, authors: ['Alice'], files: 3, added: 10, deleted: 2, maxRisk: null, commitsTruncated: false };

describe('digest helpers', () => {
  it('valide les adresses simples et refuse les noms affichés', () => {
    expect(isValidEmail('equipe@exemple.fr')).toBe(true);
    expect(isValidEmail('Equipe <equipe@exemple.fr>')).toBe(false);
    expect(isValidEmail('equipe@exemple')).toBe(false);
    expect(isValidEmail('a b@exemple.fr')).toBe(false);
  });

  it('découpe une liste collée et une liste d’éléments', () => {
    expect(splitAddresses('a@b.fr; c@d.fr,\n<e@f.fr>')).toEqual(['a@b.fr', 'c@d.fr', 'e@f.fr']);
    expect(linesToItems('- un\n\n• deux\n  trois  ')).toEqual(['un', 'deux', 'trois']);
  });
});

describe('DigestNew', () => {
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ imports: [DigestNew], providers: [provideHttpClient(), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(I18nService).use('fr');
  });

  afterEach(() => http.verify());

  async function render() {
    const fixture = TestBed.createComponent(DigestNew);
    fixture.componentRef.setInput('model', 'llama3.2:3b');
    fixture.componentRef.setInput('preselected', 1);
    fixture.detectChanges();
    http.expectOne('/api/repositories').flush([{ id: 1, displayName: 'alpha', path: '/repos/alpha' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('n’inclut pas le code par défaut et n’envoie rien avant l’aperçu', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    const codeToggle = element.querySelector<HTMLInputElement>('.options input[type=checkbox]')!;
    expect(codeToggle.checked).toBe(false);
    expect(element.textContent).not.toContain('Générer');
    http.expectNone('/api/digests/preview');
  });

  it('affiche le choix de la langue du rapport et l’envoie avec l’aperçu', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    const choices = [...element.querySelectorAll<HTMLButtonElement>('[aria-labelledby="report-language"] button')];
    expect(element.textContent).toContain('Langue du rapport');
    expect(choices.map((b) => b.textContent?.trim())).toEqual(['Français', 'English']);
    expect(choices[0].getAttribute('aria-checked')).toBe('true');

    choices[1].click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('.actions .primary')!.click();

    const request = http.expectOne('/api/digests/preview');
    expect(request.request.body.language).toBe('en');
    request.flush({ id: 'p', repositories: [], emptyRepositories: [], request: { includeCode: false }, model: 'm', totalBytes: 0, overviewPlanned: false });
  });

  it('affiche l’aperçu exact en texte, sans interpréter de HTML, avant de proposer la génération', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    element.querySelector<HTMLButtonElement>('.actions .primary')!.click();
    const request = http.expectOne('/api/digests/preview');
    expect(request.request.headers.get('X-Change-Intelligence')).toBe('1');
    expect(request.request.body.includeCode).toBe(false);
    expect(request.request.body.repositoryIds).toEqual([1]);
    const preview: DigestPreview = {
      id: 'p1',
      createdAtUtc: '2026-11-08T10:00:00Z',
      expiresAtUtc: '2026-11-08T10:10:00Z',
      request: { period: { fromUtc: '', toUtc: '' }, repositoryIds: [1], includeCode: false, language: 'Fr' },
      model: 'llama3.2:3b',
      repositories: [{ repositoryId: 1, repositoryName: 'alpha', text: '<<<DATA\n<img src=x onerror=alert(1)>\nDATA>>>', statistics: stats, excluded: [], codeBytes: 0, codeUnavailable: false }],
      emptyRepositories: [],
      totalBytes: 42,
      promptHash: 'h',
      overviewPlanned: false,
    };
    request.flush(preview);
    fixture.detectChanges();

    expect(element.querySelector('pre.prompt')!.textContent).toContain('<img src=x onerror=alert(1)>');
    expect(element.querySelector('pre.prompt img')).toBeNull();
    expect(element.textContent).toContain('Générer');
  });
});

describe('ReportEditor', () => {
  let http: HttpTestingController;

  const digest: DigestRecord = {
    id: 5,
    createdAtUtc: '2026-11-08T10:00:00Z',
    period: { fromUtc: '2026-11-01T00:00:00Z', toUtc: '2026-11-08T00:00:00Z' },
    repositoryIds: [1],
    language: 'Fr',
    model: 'llama3.2:3b',
    includedCode: false,
    promptHash: 'h',
    promptBytes: 100,
    status: 'Draft',
    draft: {
      subject: 'Activité',
      overview: '',
      sections: [{ repositoryId: 1, repositoryName: 'alpha', summary: '<b>gras</b>', highlights: ['Fait'], attention: [], statistics: stats, generated: true }],
    },
    error: null,
    durationMs: 1000,
    editedAtUtc: null,
    exportedAtUtc: null,
    recipientCount: 0,
    steps: [],
  };

  beforeEach(() => {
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
  });

  async function render() {
    const fixture = TestBed.createComponent(ReportEditor);
    fixture.detectChanges();
    http.expectOne('/api/digests/5').flush(digest);
    http.expectOne((r) => r.url === '/api/recipients').flush([{ id: 9, address: 'equipe@exemple.fr', lastUsedUtc: '2026-11-01T00:00:00Z' }]);
    await fixture.whenStable();
    fixture.detectChanges();
    return fixture;
  }

  it('affiche le texte du modèle sans l’interpréter et propose les adresses déjà utilisées', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    expect(element.querySelector('.email')!.textContent).toContain('<b>gras</b>');
    expect(element.querySelector('.email b')).toBeNull();
    expect(element.querySelector('.suggestion')!.textContent).toContain('equipe@exemple.fr');
    expect(element.querySelector<HTMLButtonElement>('.side .primary')!.disabled).toBe(true);
  });

  it('enregistre la relecture avant de créer le brouillon d’email', async () => {
    const fixture = await render();
    const element = fixture.nativeElement as HTMLElement;

    const summary = element.querySelector<HTMLTextAreaElement>('fieldset textarea')!;
    summary.value = 'Résumé relu';
    summary.dispatchEvent(new Event('input'));
    element.querySelector<HTMLButtonElement>('.suggestion .add')!.click();
    fixture.detectChanges();
    element.querySelector<HTMLButtonElement>('.side .primary')!.click();

    const save = http.expectOne((r) => r.method === 'PUT' && r.url === '/api/digests/5');
    expect(save.request.headers.get('X-Change-Intelligence')).toBe('1');
    expect(save.request.body.sections[0].summary).toBe('Résumé relu');
    save.flush({ ...digest, draft: { ...digest.draft!, sections: [{ ...digest.draft!.sections[0], summary: 'Résumé relu' }] } });

    const email = http.expectOne((r) => r.method === 'POST' && r.url === '/api/digests/5/email');
    expect(email.request.body).toEqual({ to: ['equipe@exemple.fr'], cc: [] });
    email.flush({ fileName: 'digest-5-20261108-101500.eml', opened: true });
    http.expectOne('/api/digests/5').flush({ ...digest, status: 'Exported' });
    http.expectOne((r) => r.url === '/api/recipients').flush([]);
    fixture.detectChanges();

    expect(element.querySelector('.exported')!.textContent).toContain('Brouillon ouvert');
  });
});
