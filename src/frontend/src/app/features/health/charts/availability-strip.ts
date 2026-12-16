import { Component, computed, inject, input, signal } from '@angular/core';
import { I18nService } from '../../../core/i18n/i18n.service';
import { Gap } from '../health.models';

const ACTIVE = '#0f9fc0';

interface Slot {
  left: number;
  width: number;
  gap: Gap;
}

/** Bande de disponibilité : la période en entier, les interruptions creusées dedans (infobulle au survol). */
@Component({
  selector: 'app-availability-strip',
  template: `
    <div class="strip" role="img" [attr.aria-label]="ariaLabel()" [style.--active]="active">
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
      <li><span class="swatch" [style.background]="active"></span>{{ i18n.t('health.active') }}</li>
      <li><span class="swatch empty"></span>{{ i18n.t('health.inactive') }}</li>
    </ul>
  `,
  styles: `
    :host {
      display: block;
    }

    .strip {
      position: relative;
      height: 18px;
      border-radius: 4px;
      background: color-mix(in srgb, var(--active) 70%, transparent);
    }

    /* Interruption : la piste est « creusée » jusqu'à la surface, bordée de 2 px de vide. */
    .gap {
      position: absolute;
      top: 0;
      bottom: 0;
      min-width: 3px;
      background: rgba(8, 10, 24, 0.92);
      box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.06) inset;
      outline: none;
      cursor: help;

      &:hover,
      &:focus-visible {
        background: rgba(255, 255, 255, 0.12);
      }
    }

    .tooltip {
      position: absolute;
      bottom: 26px;
      transform: translateX(-50%);
      pointer-events: none;
      padding: 8px 12px;
      border-radius: 10px;
      background: rgba(10, 13, 31, 0.9);
      white-space: nowrap;
      font-size: 12px;
      z-index: 2;
    }

    .value {
      font-weight: 650;
      font-size: 14px;
    }

    .label {
      color: var(--text-muted);
    }

    .scale {
      display: flex;
      justify-content: space-between;
      margin-top: 6px;
      font-size: 11px;
      color: var(--text-muted);
    }

    .legend {
      list-style: none;
      display: flex;
      gap: 18px;
      margin: 12px 0 0;
      padding: 0;
      font-size: 13px;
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

      &.empty {
        background: rgba(8, 10, 24, 0.92);
        box-shadow: 0 0 0 1px rgba(255, 255, 255, 0.2) inset;
      }
    }
  `,
})
export class AvailabilityStrip {
  protected readonly i18n = inject(I18nService);

  readonly since = input.required<string>();
  readonly until = input.required<string>();
  readonly gaps = input.required<Gap[]>();

  protected readonly active = ACTIVE;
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
