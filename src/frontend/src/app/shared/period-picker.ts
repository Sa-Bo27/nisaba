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

/** Préréglages de période en contrôle segmenté (styles globaux : .segmented). */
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
})
export class PeriodPicker {
  readonly value = model<number | null>(24);
  readonly options = input<readonly PeriodOption[]>(PERIODS);
}
