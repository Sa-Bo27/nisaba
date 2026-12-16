import { TestBed } from '@angular/core/testing';
import { alertDetail } from '../alerts/alert-format';
import { I18nService } from '../../core/i18n/i18n.service';
import { AlertRecord } from '../alerts/alert.models';
import { categoryLabel, factorText } from './risk-format';

describe('risk', () => {
  let i18n: I18nService;

  beforeEach(() => {
    i18n = TestBed.inject(I18nService);
  });

  it('traduit les facteurs, y compris les catégories', () => {
    i18n.use('fr');
    expect(factorText({ code: 'category', points: 15, values: { category: 'ci', files: '2' } }, i18n)).toBe(
      'Zone sensible : CI/CD (2 fichier(s))',
    );
    i18n.use('en');
    expect(factorText({ code: 'noTests', points: 10, values: { files: '3', lines: '240' } }, i18n)).toBe(
      'Code changed without tests (3 file(s), 240 lines)',
    );
  });

  it('garde le nom d’une catégorie ajoutée dans config.json', () => {
    expect(categoryLabel('paiement', i18n)).toBe('paiement');
  });

  it('formule l’alerte « risque élevé » à partir des codes de facteurs', () => {
    i18n.use('en');
    const alert: AlertRecord = {
      id: 1,
      repositoryId: 1,
      repositoryName: 'alpha',
      repositoryPath: '/repos/alpha',
      eventId: 3,
      detectedAtUtc: '2026-11-07T10:00:00Z',
      rule: 'highRiskChange',
      severity: 'Warning',
      key: 'abc',
      values: { kind: 'Commit', score: '72', files: '12', lines: '940', factors: 'size,category:ci,noTests', sha: 'abc' },
      acknowledgedAtUtc: null,
    };

    expect(alertDetail(alert, i18n)).toBe('Commits · 72/100 — size, CI/CD, no tests');
  });
});
