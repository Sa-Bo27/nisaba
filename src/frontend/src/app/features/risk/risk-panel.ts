import { Component, computed, inject, input, signal } from '@angular/core';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { RiskAssessment } from './risk.models';
import { RISK_STYLE, categoryLabel, factorText } from './risk-format';
import { RiskBadge } from './risk-badge';

const COLLAPSED_FILES = 12;

/**
 * Détail d'une évaluation de risque : jauge (seuils marqués), raisons du score avec leurs points,
 * zones impactées et fichiers impactés. Un score n'est jamais présenté sans ses raisons.
 */
@Component({
  selector: 'app-risk-panel',
  imports: [TranslatePipe, RiskBadge],
  template: `
    <div class="summary">
      <app-risk-badge [level]="risk().level" [score]="risk().score" />
      <span class="totals muted">{{ 'risk.totals' | t: totals() }}</span>
    </div>

    <!-- Jauge : le remplissage porte le niveau ; la piste reste visible ; seuils marqués. -->
    <div class="meter" role="meter" aria-valuemin="0" aria-valuemax="100" [attr.aria-valuenow]="risk().score"
         [attr.aria-label]="'risk.title' | t" [style.--risk]="color()">
      <span class="fill" [style.width.%]="risk().score"></span>
      @if (thresholds(); as t) {
        <span class="tick" [style.left.%]="t.medium" aria-hidden="true"></span>
        <span class="tick" [style.left.%]="t.high" aria-hidden="true"></span>
      }
    </div>
    @if (thresholds(); as t) {
      <div class="legend muted">{{ 'risk.thresholds' | t: t }}</div>
    }

    <h3>{{ 'risk.factors' | t }}</h3>
    @if (risk().factors.length === 0) {
      <p class="muted none">{{ 'risk.noFactors' | t }}</p>
    }
    <ul class="factors">
      @for (factor of sortedFactors(); track $index) {
        <li>
          <span class="points">{{ 'risk.points' | t: { points: factor.points } }}</span>
          <span>{{ factorLabel(factor) }}</span>
        </li>
      }
    </ul>

    @if (!compact()) {
      @if (risk().areas.length > 0) {
        <h3>{{ 'risk.areas' | t }}</h3>
        <ul class="areas">
          @for (area of risk().areas.slice(0, 8); track area.area) {
            <li>
              <span class="mono area">{{ area.area }}</span>
              <span class="bar" aria-hidden="true"><span [style.width.%]="areaShare(area.added + area.deleted)"></span></span>
              <span class="mono muted lines">+{{ area.added }} −{{ area.deleted }}</span>
            </li>
          }
        </ul>
      }

      @if (risk().impactedFiles.length > 0) {
        <h3>{{ 'risk.files' | t }}</h3>
        <table>
          <tbody>
            @for (file of visibleFiles(); track file.path) {
              <tr>
                <td class="mono path" [title]="file.path">
                  @if (file.originalPath) {
                    <span class="muted">{{ file.originalPath }} → </span>
                  }
                  {{ file.path }}
                </td>
                <td class="cats">
                  @for (category of file.categories; track category) {
                    <span class="cat">{{ label(category) }}</span>
                  }
                </td>
                <td class="mono num">
                  @if (file.added === null && file.deleted === null) {
                    <span class="muted">—</span>
                  } @else {
                    <span class="add">+{{ file.added }}</span> <span class="del">−{{ file.deleted }}</span>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
        @if (risk().impactedFiles.length > collapsedFiles) {
          <button type="button" class="more" (click)="expanded.set(!expanded())">
            {{ expanded() ? ('risk.showFewerFiles' | t) : ('risk.showAllFiles' | t: { count: risk().impactedFiles.length }) }}
          </button>
        }
      }
    }
  `,
  styles: `
    :host {
      display: block;
    }

    .summary {
      display: flex;
      align-items: center;
      gap: 12px;
      flex-wrap: wrap;
    }

    .totals {
      font-size: var(--fs-md);
    }

    .meter {
      position: relative;
      height: 8px;
      margin: 12px 0 4px;
      border-radius: var(--radius-xs);
      background: color-mix(in srgb, var(--risk) 16%, var(--track));
    }

    .fill {
      display: block;
      height: 100%;
      border-radius: var(--radius-xs);
      background: var(--risk);
      box-shadow: 0 0 10px color-mix(in srgb, var(--risk) 60%, transparent);
    }

    .tick {
      position: absolute;
      top: -3px;
      bottom: -3px;
      width: 1px;
      background: var(--text-muted);
    }

    .legend {
      font-size: var(--fs-sm);
    }

    h3 {
      margin: 16px 0 8px;
      font-size: var(--fs-xs);
      font-weight: 600;
      letter-spacing: var(--tracking-caps);
      text-transform: uppercase;
      color: var(--text-muted);
    }

    .none {
      margin: 0;
      font-size: var(--fs-md);
    }

    .factors {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 6px;
      font-size: var(--fs-md);

      li {
        display: flex;
        gap: 10px;
        align-items: baseline;
      }
    }

    .points {
      flex: none;
      min-width: 34px;
      font-weight: 700;
      font-variant-numeric: tabular-nums;
      color: var(--text);
    }

    .areas {
      list-style: none;
      margin: 0;
      padding: 0;

      li {
        display: grid;
        grid-template-columns: minmax(80px, 160px) 1fr auto;
        gap: 10px;
        align-items: center;
        padding: 3px 0;
        font-size: var(--fs-md);
      }
    }

    .area {
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .bar {
      height: 6px;
      border-radius: 3px;
      background: var(--track);

      span {
        display: block;
        height: 100%;
        border-radius: 3px;
        background: var(--series);
      }
    }

    .lines {
      font-size: var(--fs-sm);
    }

    table {
      width: 100%;
      border-collapse: collapse;
      font-size: var(--fs-md);
    }

    td {
      padding: 5px 6px;
      border-top: 1px solid var(--divider);
      vertical-align: middle;
    }

    .path {
      max-width: 0;
      width: 100%;
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }

    .cats {
      white-space: nowrap;
    }

    .cat {
      margin-left: 4px;
      padding: 0 7px;
      border-radius: var(--radius-pill);
      font-size: var(--fs-xs);
      color: var(--violet);
      border: 1px solid color-mix(in srgb, var(--violet) 40%, transparent);
    }

    .num {
      text-align: right;
      white-space: nowrap;
      font-variant-numeric: tabular-nums;
    }

    .add {
      color: var(--ok);
    }

    .del {
      color: var(--danger);
    }

    .more {
      margin-top: 8px;
      padding: 4px 10px;
      font-size: var(--fs-sm);
      background: transparent;
    }
  `,
})
export class RiskPanel {
  private readonly i18n = inject(I18nService);

  readonly risk = input.required<RiskAssessment>();
  /** Seuils de l'agent (affichés sur la jauge), si connus. */
  readonly thresholds = input<{ medium: number; high: number } | null>(null);
  /** Version courte (dans la chronologie) : jauge et raisons seulement. */
  readonly compact = input(false);

  protected readonly collapsedFiles = COLLAPSED_FILES;
  protected readonly expanded = signal(false);

  protected readonly color = computed(() => RISK_STYLE[this.risk().level].color);

  protected readonly sortedFactors = computed(() => [...this.risk().factors].sort((a, b) => b.points - a.points));

  protected readonly totals = computed(() => ({
    files: this.i18n.number(this.risk().files),
    added: this.i18n.number(this.risk().added),
    deleted: this.i18n.number(this.risk().deleted),
  }));

  protected readonly visibleFiles = computed(() =>
    this.expanded() ? this.risk().impactedFiles : this.risk().impactedFiles.slice(0, COLLAPSED_FILES),
  );

  private readonly maxAreaLines = computed(() => Math.max(1, ...this.risk().areas.map((a) => a.added + a.deleted)));

  protected areaShare(lines: number): number {
    return (lines / this.maxAreaLines()) * 100;
  }

  protected factorLabel(factor: RiskAssessment['factors'][number]): string {
    return factorText(factor, this.i18n);
  }

  protected label(category: string): string {
    return categoryLabel(category, this.i18n);
  }
}
