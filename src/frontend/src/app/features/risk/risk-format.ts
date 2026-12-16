import { I18nService } from '../../core/i18n/i18n.service';
import { RiskFactor, RiskLevel } from './risk.models';

/** Niveaux de risque en palette de statuts réservée, toujours avec icône et libellé. */
export const RISK_STYLE: Record<RiskLevel, { color: string; icon: string }> = {
  Low: { color: '#0ca30c', icon: '✓' },
  Medium: { color: '#fab219', icon: '!' },
  High: { color: '#d03b3b', icon: '▲' },
};

/** Libellé d'une catégorie ; une catégorie ajoutée dans config.json garde son nom. */
export function categoryLabel(name: string, i18n: I18nService): string {
  const key = `risk.category.${name}`;
  const label = i18n.t(key);
  return label === key ? name : label;
}

export function factorText(factor: RiskFactor, i18n: I18nService): string {
  const values = { ...factor.values };
  if (factor.code === 'category' && values['category']) {
    values['category'] = categoryLabel(values['category'], i18n);
  }
  return i18n.t(`risk.factor.${factor.code}`, values);
}

/** Liste « size,category:ci » d'une alerte → libellés courts traduits. */
export function factorCodesText(codes: string, i18n: I18nService): string {
  return codes
    .split(',')
    .filter((code) => code.length > 0)
    .map((code) => (code.startsWith('category:') ? categoryLabel(code.slice('category:'.length), i18n) : i18n.t(`risk.factorShort.${code}`)))
    .join(', ');
}
