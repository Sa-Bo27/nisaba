import { Component, computed, inject, input, signal } from '@angular/core';
import { I18nService } from '../../../core/i18n/i18n.service';
import { AgentRunStatus } from '../../../core/agent/agent.models';
import { StatusGlyph, StatusIcon } from '../../../shared/status-icon';

/** Couleurs de statut du thème (bon / attention / critique / neutre), toujours avec symbole et libellé. */
const STATUS_STYLE: Record<AgentRunStatus, { color: string; icon: StatusGlyph }> = {
  Succeeded: { color: 'var(--ok)', icon: 'check' },
  PartialFailure: { color: 'var(--warn)', icon: 'alert' },
  Failed: { color: 'var(--danger)', icon: 'cross' },
  Cancelled: { color: 'var(--neutral)', icon: 'dash' },
};

const ORDER: AgentRunStatus[] = ['Succeeded', 'PartialFailure', 'Failed', 'Cancelled'];

/** Répartition des statuts en barre empilée : segments séparés par 2 px de surface, légende toujours présente. */
@Component({
  selector: 'app-status-bar',
  imports: [StatusIcon],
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
          <span class="icon" [style.background]="segment.color"><app-status-icon [glyph]="segment.icon" /></span>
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
      border-radius: var(--radius-xs);
      overflow: hidden;
      background: var(--track);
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
      font-size: var(--fs-md);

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
      border-radius: var(--radius-xs);
      color: var(--on-status);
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
