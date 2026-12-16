import { Component, input, model } from '@angular/core';
import { TranslatePipe } from '../core/i18n/i18n.service';

export interface PeriodOption {
  /** Durée en heures ; null = tout l'historique. */
  hours: number | null;
  label: string;
}

export const PERIODS: readonly PeriodOption[] = [
  { hours: 1, label: 'periods.h1' },
  { hours: 24, label: 'periods.h24' },
  { hours: 168, label: 'periods.d7' },
  { hours: 720, label: 'periods.d30' },
  { hours: null, label: 'periods.all' },
];

/** Préréglages de période en contrôle segmenté (le filtre que tout le monde cherche en premier). */
@Component({
  selector: 'app-period-picker',
  imports: [TranslatePipe],
  template: `
    <div class="segmented" role="radiogroup" [attr.aria-label]="'common.period' | t">
      @for (option of options(); track option.label) {
        <button
          type="button"
          role="radio"
          [attr.aria-checked]="value() === option.hours"
          [class.selected]="value() === option.hours"
          (click)="value.set(option.hours)"
        >
          {{ option.label | t }}
        </button>
      }
    </div>
  `,
  styles: `
    .segmented {
      display: inline-flex;
      padding: 4px;
      gap: 2px;
      border-radius: 12px;
      background: rgba(0, 0, 0, 0.25);
      border: 1px solid var(--glass-border);
    }

    button {
      padding: 6px 12px;
      border: none;
      background: transparent;
      color: var(--text-muted);
      font-size: 13px;
      border-radius: 9px;

      &:hover {
        box-shadow: none;
        color: var(--text);
      }

      &.selected {
        color: var(--text);
        background: linear-gradient(135deg, rgba(56, 225, 255, 0.28), rgba(160, 124, 255, 0.22));
        box-shadow: inset 0 0 0 1px rgba(56, 225, 255, 0.4);
      }
    }
  `,
})
export class PeriodPicker {
  readonly value = model<number | null>(24);
  readonly options = input<readonly PeriodOption[]>(PERIODS);
}
