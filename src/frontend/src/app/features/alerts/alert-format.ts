import { shortSha } from '../events/event-format';
import { I18nService } from '../../core/i18n/i18n.service';
import { factorCodesText } from '../risk/risk-format';
import { AlertRecord, AlertSeverity } from './alert.models';
import { StatusGlyph } from '../../shared/status-icon';

/** Symbole de chaque gravité : la couleur (--danger / --warn / --neutral) n'est jamais seule, le libellé suit toujours. */
export const SEVERITY_ICONS: Record<AlertSeverity, StatusGlyph> = { Critical: 'cross', Warning: 'alert', Info: 'info' };

export function alertTitle(alert: AlertRecord, i18n: I18nService): string {
  return i18n.t(`rule.${alert.rule}.title`);
}

/** Détail traduit à partir des valeurs structurées enregistrées par l'agent. */
export function alertDetail(alert: AlertRecord, i18n: I18nService): string {
  const values = { ...alert.values };
  if (alert.rule === 'protectedBranchCommit') {
    values['sha'] = shortSha(values['sha']);
    const commits = Number(values['commits'] ?? '1');
    if (commits > 1) {
      values['subject'] = `${values['subject']} (+${commits - 1})`;
    }
  }
  if (alert.rule === 'highRiskChange') {
    values['kind'] = i18n.t(`risk.kind.${values['kind']}`);
    values['factors'] = factorCodesText(values['factors'] ?? '', i18n);
  }
  if (alert.rule === 'sensitiveFile' && values['change']) {
    values['change'] = i18n.t(`eventType.${values['change']}`);
  }
  return i18n.t(`rule.${alert.rule}.detail`, values);
}
