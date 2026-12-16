import { I18nService } from '../../core/i18n/i18n.service';
import { DigestPeriod, DigestStatistics } from './digest.models';

/** « 2 commits · 3 fichiers · +10 / −2 · Alice, Bob » */
export function statisticsLine(i18n: I18nService, s: DigestStatistics): string {
  const parts = [i18n.plural('commits.count', s.commits), i18n.plural('reports.files', s.files), `+${i18n.number(s.added)} / −${i18n.number(s.deleted)}`];
  if (s.authors.length > 0) {
    parts.push(s.authors.join(', '));
  }
  return parts.join(' · ');
}

/** Période affichée en dates locales, la fin étant exclue. */
export function periodLabel(i18n: I18nService, period: DigestPeriod): string {
  const format = new Intl.DateTimeFormat(i18n.locale(), { day: 'numeric', month: 'short', year: 'numeric' });
  const from = new Date(period.fromUtc);
  const to = new Date(new Date(period.toUtc).getTime() - 1);
  return from.toDateString() === to.toDateString() ? format.format(from) : `${format.format(from)} → ${format.format(to)}`;
}

/** Taille lisible : « 12,4 ko ». */
export function bytesLabel(i18n: I18nService, bytes: number): string {
  const [b, kb] = i18n.language() === 'fr' ? ['o', 'ko'] : ['B', 'KB'];
  return bytes < 1024 ? `${i18n.number(bytes)} ${b}` : `${i18n.number(bytes / 1024, { maximumFractionDigits: 1 })} ${kb}`;
}
