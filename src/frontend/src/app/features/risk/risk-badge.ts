import { Component, computed, input } from '@angular/core';
import { TranslatePipe } from '../../core/i18n/i18n.service';
import { RiskLevel } from './risk.models';
import { RISK_STYLE } from './risk-format';
import { StatusIcon } from '../../shared/status-icon';

/** Niveau de risque en pastille : icône + libellé + score, jamais la couleur seule. */
@Component({
  selector: 'app-risk-badge',
  imports: [TranslatePipe, StatusIcon],
  template: `
    <span class="risk" [style.--risk]="style().color" [attr.title]="('risk.title' | t) + ' ' + score() + '/100'">
      <span class="icon"><app-status-icon [glyph]="style().icon" /></span>
      {{ 'risk.level.' + level() | t }}
      <span class="score">{{ score() }}</span>
    </span>
  `,
  styles: `
    .risk {
      display: inline-flex;
      align-items: center;
      gap: 6px;
      padding: 1px 9px 1px 4px;
      border-radius: var(--radius-pill);
      font-size: var(--fs-sm);
      font-weight: 600;
      white-space: nowrap;
      color: var(--text);
      background: color-mix(in srgb, var(--risk) 14%, transparent);
      border: 1px solid color-mix(in srgb, var(--risk) 45%, transparent);
    }

    .icon {
      display: grid;
      place-items: center;
      width: 16px;
      height: 16px;
      border-radius: 50%;
      color: var(--on-status);
      background: var(--risk);
      --glyph-size: 10px;
    }

    .score {
      font-weight: 500;
      color: var(--text-muted);
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class RiskBadge {
  readonly level = input.required<RiskLevel>();
  readonly score = input.required<number>();

  protected readonly style = computed(() => RISK_STYLE[this.level()]);
}
