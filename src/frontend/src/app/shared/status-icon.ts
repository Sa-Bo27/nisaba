import { Component, computed, input } from '@angular/core';

/** Symboles de statut. Le parent fournit la couleur (currentColor) et le fond. */
export type StatusGlyph = 'check' | 'alert' | 'cross' | 'up' | 'dash' | 'info';

// Tracés 12×12 en trait arrondi : rendu identique sur toutes les plateformes, contrairement aux caractères ✓ ! ✕ ▲.
const PATHS: Record<StatusGlyph, string> = {
  check: 'M2.6 6.4l2.3 2.3 4.5-5',
  alert: 'M6 2.6v4.3M6 9.3v.1',
  cross: 'M3.2 3.2l5.6 5.6M8.8 3.2l-5.6 5.6',
  up: 'M6 3.2l3.3 5.4H2.7z',
  dash: 'M3.3 6h5.4',
  info: 'M6 5.4v3.9M6 2.8v.1',
};

/** Symbole de statut en SVG ; taille réglable par la variable --glyph-size (10 px par défaut). */
@Component({
  selector: 'app-status-icon',
  host: { 'aria-hidden': 'true' },
  template: `
    <svg viewBox="0 0 12 12" [class.filled]="glyph() === 'up'"><path [attr.d]="path()" /></svg>
  `,
  styles: `
    :host {
      display: inline-flex;
      flex: none;
      width: var(--glyph-size, 10px);
      height: var(--glyph-size, 10px);
    }

    svg {
      width: 100%;
      height: 100%;
      fill: none;
      stroke: currentColor;
      stroke-width: 1.8;
      stroke-linecap: round;
      stroke-linejoin: round;

      &.filled {
        fill: currentColor;
      }
    }
  `,
})
export class StatusIcon {
  readonly glyph = input.required<StatusGlyph>();

  protected readonly path = computed(() => PATHS[this.glyph()]);
}
