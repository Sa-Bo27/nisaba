import { TestBed } from '@angular/core/testing';
import { en } from './en';
import { fr } from './fr';
import { I18nService } from './i18n.service';

function keys(node: object, prefix = ''): string[] {
  return Object.entries(node).flatMap(([key, value]) =>
    value !== null && typeof value === 'object' ? keys(value, `${prefix}${key}.`) : [`${prefix}${key}`],
  );
}

describe('I18nService', () => {
  let i18n: I18nService;

  beforeEach(() => {
    TestBed.configureTestingModule({});
    i18n = TestBed.inject(I18nService);
  });

  it('les deux dictionnaires ont exactement les mêmes clés', () => {
    expect(keys(en).sort()).toEqual(keys(fr).sort());
  });

  it('traduit selon la langue choisie, avec paramètres', () => {
    i18n.use('fr');
    expect(i18n.t('nav.events')).toBe('Événements');
    expect(i18n.t('attention.failedRuns', { count: 3 })).toBe('3 cycle(s) entièrement en échec.');

    i18n.use('en');
    expect(i18n.t('nav.events')).toBe('Events');
    expect(document.documentElement.lang).toBe('en');
  });

  it('renvoie la clé si elle est inconnue', () => {
    expect(i18n.t('does.not.exist')).toBe('does.not.exist');
  });

  it('formate les durées relatives dans la langue choisie', () => {
    const now = Date.parse('2026-10-29T12:00:00Z');
    // Intl insère des espaces insécables (fines en français) : on les normalise pour comparer.
    const relative = (iso: string) => i18n.relative(iso, now).replace(/\s/g, ' ');
    i18n.use('en');
    expect(relative('2026-10-29T11:58:00Z')).toBe('2 min ago');
    i18n.use('fr');
    expect(relative('2026-10-29T11:58:00Z')).toBe('il y a 2 min');
  });
});

describe('I18nService.plural', () => {
  it('accorde selon la langue (0 et 1 au singulier en français)', () => {
    const i18n = TestBed.inject(I18nService);
    i18n.use('fr');
    expect(i18n.plural('repositories.events', 1)).toBe('1 événement');
    expect(i18n.plural('repositories.events', 0)).toBe('0 événement');
    expect(i18n.plural('repositories.events', 58)).toBe('58 événements');
    i18n.use('en');
    expect(i18n.plural('repositories.events', 1)).toBe('1 event');
    expect(i18n.plural('repositories.events', 0)).toBe('0 events');
  });
});
