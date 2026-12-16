import { TestBed } from '@angular/core/testing';
import { commitBody, eventDetail, eventTone, shortSha } from './event-format';
import { I18nService } from '../../core/i18n/i18n.service';
import { EventRecord } from './event.models';

const base: EventRecord = {
  id: 1,
  repositoryId: 1,
  repositoryName: 'alpha',
  repositoryPath: '/repos/alpha',
  detectedAtUtc: '2026-10-29T10:00:00Z',
  type: 'FileModified',
  summary: 'Modifié : src/app.cs',
  beforeValue: null,
  afterValue: 'Modified',
  filePath: 'src/app.cs',
  commits: null,
  risk: null,
};

describe('eventDetail', () => {
  let i18n: I18nService;

  beforeEach(() => {
    i18n = TestBed.inject(I18nService);
    i18n.use('en');
  });

  it('reconstruit le détail dans la langue de l’interface, sans le résumé français de l’agent', () => {
    expect(eventDetail({ ...base, type: 'NewCommit', beforeValue: 'a1b2c3d4e5', afterValue: 'f6a7b8c9d0', filePath: null }, i18n)).toBe(
      'a1b2c3d → f6a7b8c',
    );
    expect(eventDetail({ ...base, type: 'BranchChanged', beforeValue: 'main', afterValue: null, filePath: null }, i18n)).toBe(
      'main → detached HEAD',
    );
    expect(eventDetail({ ...base, type: 'FirstObserved', filePath: null }, i18n)).toBe('Baseline state');
  });

  it('affiche le sujet du commit le plus récent quand l’agent a lu les commits', () => {
    const commits = {
      truncated: false,
      commits: [
        { sha: 'f6a7b8c9d0e1', author: 'Zoé', authoredAtUtc: '2026-10-30T09:00:00Z', message: 'Ajoute l’ingestion\n\nDétail' },
        { sha: 'a1b2c3d4e5f6', author: 'Bob', authoredAtUtc: '2026-10-30T08:00:00Z', message: 'Base' },
      ],
    };
    expect(eventDetail({ ...base, type: 'NewCommit', beforeValue: 'a', afterValue: 'f6a7b8c9d0e1', filePath: null, commits }, i18n)).toBe(
      'f6a7b8c Ajoute l’ingestion',
    );
    expect(commitBody(commits.commits[0])).toBe('Détail');
    expect(commitBody(commits.commits[1])).toBe('');
  });

  it('signale un fichier « modifié à nouveau » (statut inchangé)', () => {
    expect(eventDetail({ ...base, beforeValue: 'Modified', afterValue: 'Modified' }, i18n)).toBe('src/app.cs · modified again');
    expect(eventDetail(base, i18n)).toBe('src/app.cs');
  });

  it('donne une couleur à chaque type et raccourcit les SHA', () => {
    expect(eventTone('ProbeFailed')).toBe('tone-failure');
    expect(shortSha('0123456789abcdef')).toBe('0123456');
    expect(shortSha(null)).toBe('—');
  });
});
