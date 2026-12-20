import { Component, computed, inject, input, signal } from '@angular/core';
import { I18nService } from '../../../core/i18n/i18n.service';
import { Gap } from '../health.models';

interface Slot {
  left: number;
  width: number;
  gap: Gap;
}

/** Bande de disponibilité : la période en entier, les interruptions creusées dedans (infobulle au survol). */
@Component({
  selector: 'app-availability-strip',
  template: `
    <div class="strip" role="img" [attr.aria-label]="ariaLabel()">
      @for (slot of slots(); track slot.gap.fromUtc) {
        <span
          class="gap"
          tabindex="0"
          [style.left.%]="slot.left"
          [style.width.%]="slot.width"
          (pointerenter)="hovered.set(slot)"
          (pointerleave)="hovered.set(null)"
          (focus)="hovered.set(slot)"
          (blur)="hovered.set(null)"
        ></span>
      }
      @if (hovered(); as slot) {
        <div class="tooltip glass" [style.left.%]="slot.left + slot.width / 2">
          <div class="value">{{ i18n.duration(seconds(slot.gap)) }}</div>
          <div class="label">{{ i18n.time(slot.gap.fromUtc, true) }} → {{ i18n.time(slot.gap.toUtc, true) }}</div>
        </div>
      }
    </div>
    <div class="scale">
      <span>{{ i18n.time(since(), true) }}</span>
      <span>{{ i18n.time(until(), true) }}</span>
    </div>
    <ul class="legend">
      <li><span class="swatch active"></span>{{ i18n.t('health.active') }}</li>
      <li><span class="swatch inactive"></span>{{ i18n.t('health.inactive') }}</li>
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }

    .strip {
      position: relative;
      height: 18px;
      border-radius: var(--radius-xs);
      background: color-mix(in srgb, var(--series) 70%, transparent);
    }

    /* Interruption : la piste est « creusée » jusqu'à la surface. */
    .gap {
      position: absolute;
      top: 0;
      bottom: 0;
      min-width: 3px;
      background: var(--surface-solid);
      box-shadow: 0 0 0 1px var(--divider) inset;
      outline: none;
      cursor: help;

      &:hover,
      &:focus-visible {
        background: var(--glass-bg-strong);
      }
    }

    .tooltip {
      position: absolute;
      bottom: 26px;
      transform: translateX(-50%);
      pointer-events: none;
      padding: 8px 12px;
      border-radius: var(--radius-sm);
      background: var(--surface-solid);
      white-space: nowrap;
      font-size: var(--fs-sm);
      z-index: 2;
    }

    .value {
      font-weight: 600;
      font-size: var(--fs-base);
    }

    .label {
      color: var(--text-muted);
    }

    .scale {
      display: flex;
      justify-content: space-between;
      margin-top: 6px;
      font-size: var(--fs-xs);
      color: var(--text-muted);
    }

    .legend {
      list-style: none;
      display: flex;
      gap: 18px;
      margin: 12px 0 0;
      padding: 0;
      font-size: var(--fs-md);
      color: var(--text-muted);

      li {
        display: flex;
        align-items: center;
        gap: 8px;
      }
    }

    .swatch {
      width: 14px;
      height: 10px;
      border-radius: 3px;

      &.active {
        background: color-mix(in srgb, var(--series) 70%, transparent);
      }

      &.inactive {
        background: var(--surface-solid);
        box-shadow: 0 0 0 1px var(--glass-border) inset;
      }
    }
  `,
})
export class AvailabilityStrip {
  protected readonly i18n = inject(I18nService);

  readonly since = input.required<string>();
  readonly until = input.required<string>();
  readonly gaps = input.required<Gap[]>();

  protected readonly hovered = signal<Slot | null>(null);

  protected readonly slots = computed<Slot[]>(() => {
    const start = Date.parse(this.since());
    const span = Math.max(1, Date.parse(this.until()) - start);
    return this.gaps().map((gap) => ({
      left: ((Date.parse(gap.fromUtc) - start) / span) * 100,
      width: ((Date.parse(gap.toUtc) - Date.parse(gap.fromUtc)) / span) * 100,
      gap,
    }));
  });

  protected readonly ariaLabel = computed(
    () => `${this.i18n.t('health.availabilityTitle')} : ${this.gaps().length} ${this.i18n.t('health.inactive').toLowerCase()}`,
  );

  protected seconds(gap: Gap): number {
    return (Date.parse(gap.toUtc) - Date.parse(gap.fromUtc)) / 1000;
  }
}
