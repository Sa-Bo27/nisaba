import { DOCUMENT, Injectable, Pipe, PipeTransform, computed, inject, signal } from '@angular/core';
import { en } from './en';
import { Dictionary, fr } from './fr';

export type Language = 'fr' | 'en';

const DICTIONARIES: Record<Language, Dictionary> = { fr, en };
const STORAGE_KEY = 'ci.language';

/**
 * Traduction à l'exécution (changement de langue sans rechargement), clés typées par le dictionnaire
 * français. Langue initiale : choix mémorisé, sinon langue du navigateur.
 */
@Injectable({ providedIn: 'root' })
export class I18nService {
  private readonly document = inject(DOCUMENT);

  readonly language = signal<Language>(this.initialLanguage());

  /** Locale pour Intl (dates, nombres) : suit la langue choisie. */
  readonly locale = computed(() => (this.language() === 'fr' ? 'fr-FR' : 'en-GB'));

  constructor() {
    this.document.documentElement.lang = this.language();
  }

  use(language: Language): void {
    this.language.set(language);
    this.document.documentElement.lang = language;
    try {
      this.document.defaultView?.localStorage.setItem(STORAGE_KEY, language);
    } catch {
      // Stockage indisponible (navigation privée) : le choix vaut pour la session.
    }
  }

  /** « dashboard.title », avec paramètres {nom} ; la clé elle-même si elle est inconnue. */
  t(key: string, params?: Record<string, string | number>): string {
    const value = lookup(DICTIONARIES[this.language()], key) ?? lookup(fr, key);
    if (typeof value !== 'string') {
      return key;
    }
    return params ? value.replace(/\{(\w+)\}/g, (_, name: string) => String(params[name] ?? `{${name}}`)) : value;
  }

  /** Clé plurielle : « key.one » ou « key.other » selon la langue, {count} formaté. */
  plural(key: string, count: number, params: Record<string, string | number> = {}): string {
    const form = new Intl.PluralRules(this.locale()).select(count) === 'one' ? 'one' : 'other';
    return this.t(`${key}.${form}`, { ...params, count: this.number(count) });
  }

  number(value: number, options?: Intl.NumberFormatOptions): string {
    return new Intl.NumberFormat(this.locale(), options).format(value);
  }

  percent(ratio: number): string {
    return this.number(ratio, { style: 'percent', maximumFractionDigits: 0 });
  }

  /** « il y a 12 s », « 3 min ago »… */
  relative(isoDate: string, now = Date.now()): string {
    const seconds = Math.round((new Date(isoDate).getTime() - now) / 1000);
    const format = new Intl.RelativeTimeFormat(this.locale(), { numeric: 'auto', style: 'short' });
    const abs = Math.abs(seconds);
    if (abs < 60) return format.format(seconds, 'second');
    if (abs < 3600) return format.format(Math.round(seconds / 60), 'minute');
    if (abs < 86400) return format.format(Math.round(seconds / 3600), 'hour');
    return format.format(Math.round(seconds / 86400), 'day');
  }

  /** « 1 h 20 min », « 45 s » : unités identiques en français et en anglais. */
  duration(totalSeconds: number): string {
    const seconds = Math.round(totalSeconds);
    if (seconds < 60) return `${seconds} s`;
    const minutes = Math.round(seconds / 60);
    if (minutes < 60) return `${minutes} min`;
    const hours = Math.floor(minutes / 60);
    if (hours < 48) return minutes % 60 === 0 ? `${hours} h` : `${hours} h ${minutes % 60} min`;
    return `${this.number(Math.round(hours / 24))} ${this.language() === 'fr' ? 'j' : 'd'}`;
  }

  bytes(value: number): string {
    const units = this.language() === 'fr' ? ['o', 'Ko', 'Mo', 'Go'] : ['B', 'KB', 'MB', 'GB'];
    let size = value;
    let unit = 0;
    while (size >= 1024 && unit < units.length - 1) {
      size /= 1024;
      unit++;
    }
    return `${this.number(size, { maximumFractionDigits: unit === 0 ? 0 : 1 })} ${units[unit]}`;
  }

  /** Heure seule (axes, tooltips) ou date courte si la période dépasse un jour. */
  time(isoDate: string, withDate = false): string {
    return new Intl.DateTimeFormat(this.locale(), withDate
      ? { day: '2-digit', month: 'short', hour: '2-digit', minute: '2-digit' }
      : { hour: '2-digit', minute: '2-digit' }).format(new Date(isoDate));
  }

  /** « Aujourd'hui », « Hier » ou la date longue. */
  day(isoDate: string, now = Date.now()): string {
    const date = new Date(isoDate);
    const today = new Date(now);
    const startOfDay = (d: Date) => new Date(d.getFullYear(), d.getMonth(), d.getDate()).getTime();
    const diffDays = Math.round((startOfDay(today) - startOfDay(date)) / 86_400_000);
    if (diffDays === 0) return this.t('events.today');
    if (diffDays === 1) return this.t('events.yesterday');
    return new Intl.DateTimeFormat(this.locale(), { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' }).format(date);
  }

  dateTime(isoDate: string): string {
    return new Intl.DateTimeFormat(this.locale(), { dateStyle: 'medium', timeStyle: 'medium' }).format(new Date(isoDate));
  }

  private initialLanguage(): Language {
    try {
      const stored = this.document.defaultView?.localStorage.getItem(STORAGE_KEY);
      if (stored === 'fr' || stored === 'en') {
        return stored;
      }
    } catch {
      // Stockage indisponible : langue du navigateur.
    }
    return (this.document.defaultView?.navigator.language ?? 'fr').toLowerCase().startsWith('fr') ? 'fr' : 'en';
  }
}

function lookup(dictionary: unknown, key: string): unknown {
  return key.split('.').reduce<unknown>(
    (node, part) => (node !== null && typeof node === 'object' ? (node as Record<string, unknown>)[part] : undefined),
    dictionary,
  );
}

/** {{ 'nav.events' | t }} — impur : se réévalue quand la langue change. */
@Pipe({ name: 't', pure: false })
export class TranslatePipe implements PipeTransform {
  private readonly i18n = inject(I18nService);

  transform(key: string, params?: Record<string, string | number>): string {
    return this.i18n.t(key, params);
  }
}
