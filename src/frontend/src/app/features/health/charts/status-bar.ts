import { Component, computed, inject, input, signal } from '@angular/core';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AgentRunStatus } from '../../../core/agent/agent.models';

/**
 * Palette de statuts réservée (bon / avertissement / critique) + neutre pour « annulé » :
 * jamais réutilisée pour une série, toujours accompagnée d'une icône et d'un libellé.
 */
const STATUS_STYLE: Record<AgentRunStatus, { color: string; icon: string }> = {
  Succeeded: { color: '#0ca30c', icon: '✓' },
  PartialFailure: { color: '#fab219', icon: '!' },
  Failed: { color: '#d03b3b', icon: '✕' },
  Cancelled: { color: '#6b7190', icon: '–' },
};

const ORDER: AgentRunStatus[] = ['Succeeded', 'PartialFailure', 'Failed', 'Cancelled'];

/** Répartition des statuts en barre empilée : segments séparés par 2 px de surface, légende toujours présente. */
@Component({
  selector: 'app-status-bar',
  template: `
    <div class="bar" role="img" [attr.aria-label]="ariaLabel()">
      @for (segment of segments(); track segment.status) {
        <span
          class="segment"
          tabindex="0"
          [style.flex-grow]="segment.count"
          [style.background]="segment.color"
          [class.hovered]="hovered() === segment.status"
          (pointerenter)="hovered.set(segment.status)"
          (pointerleave)="hovered.set(null)"
          (focus)="hovered.set(segment.status)"
          (blur)="hovered.set(null)"
        ></span>
      }
    </div>
    <ul class="legend">
      @for (segment of all(); track segment.status) {
        <li [class.dim]="hovered() !== null && hovered() !== segment.status">
          <span class="icon" [style.background]="segment.color" aria-hidden="true">{{ segment.icon }}</span>
          <span class="name">{{ i18n.t('runStatus.' + segment.status) }}</span>
          <span class="count">{{ i18n.number(segment.count) }}</span>
          <span class="share">{{ total() ? i18n.percent(segment.count / total()) : '—' }}</span>
        </li>
      }
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }

    .bar {
      display: flex;
      gap: 2px;
      height: 14px;
      border-radius: 4px;
      overflow: hidden;
      background: rgba(255, 255, 255, 0.04);
    }

    .segment {
      flex-basis: 3px;
      min-width: 3px;
      outline: none;
      transition: filter 0.15s;

      &.hovered {
        filter: brightness(1.25);
      }
    }

    .legend {
      list-style: none;
      margin: 14px 0 0;
      padding: 0;
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: 8px 16px;
      font-size: 13px;

      li {
        display: flex;
        align-items: center;
        gap: 8px;
        transition: opacity 0.15s;

        &.dim {
          opacity: 0.45;
        }
      }
    }

    .icon {
      display: grid;
      place-items: center;
      width: 16px;
      height: 16px;
      border-radius: 4px;
      font-size: 10px;
      font-weight: 700;
      color: #fff;
    }

    .name {
      color: var(--text-muted);
    }

    .count {
      margin-left: auto;
      font-weight: 600;
      font-variant-numeric: tabular-nums;
    }

    .share {
      width: 44px;
      text-align: right;
      color: var(--text-faint);
      font-variant-numeric: tabular-nums;
    }
  `,
})
export class StatusBar {
  protected readonly i18n = inject(I18nService);

  readonly counts = input.required<Partial<Record<AgentRunStatus, number>>>();

  protected readonly hovered = signal<AgentRunStatus | null>(null);

  protected readonly all = computed(() =>
    ORDER.map((status) => ({ status, count: this.counts()[status] ?? 0, ...STATUS_STYLE[status] })),
  );

  protected readonly segments = computed(() => this.all().filter((s) => s.count > 0));

  protected readonly total = computed(() => this.all().reduce((sum, s) => sum + s.count, 0));

  protected readonly ariaLabel = computed(() =>
    this.all().map((s) => `${this.i18n.t('runStatus.' + s.status)} ${s.count}`).join(', '),
  );
}
