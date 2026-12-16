import { Component, DestroyRef, ElementRef, computed, inject, input, signal } from '@angular/core';
import { I18nService } from '../../../core/i18n/i18n.service';
import { HealthBucket } from '../health.models';

/** Couleur de la série, validée (luminosité, saturation, contraste ≥ 3:1) sur la surface de verre sombre. */
const SERIES = '#0f9fc0';
const HEIGHT = 220;
const MARGIN = { top: 16, right: 64, bottom: 28, left: 52 };

interface Point {
  x: number;
  y: number | null;
  bucket: HealthBucket;
}

/**
 * Durée médiane des cycles par tranche : une seule série (pas de légende, le titre la nomme),
 * trait de 2 px, voile à 10 %, valeur directe en bout de courbe, repère vertical + infobulle
 * au survol et au clavier (flèches gauche / droite).
 */
@Component({
  selector: 'app-duration-chart',
  host: {
    tabindex: '0',
    role: 'img',
    '[attr.aria-label]': 'ariaLabel()',
    '(keydown)': 'onKey($event)',
    '(blur)': 'active.set(null)',
  },
  template: `
    <svg [attr.width]="width()" [attr.height]="height" aria-hidden="true">
      @for (tick of yTicks(); track tick.value) {
        <line class="grid" [attr.x1]="margin.left" [attr.x2]="width() - margin.right" [attr.y1]="tick.y" [attr.y2]="tick.y" />
        <text class="axis" [attr.x]="margin.left - 8" [attr.y]="tick.y" text-anchor="end" dominant-baseline="middle">{{ tick.label }}</text>
      }
      @for (tick of xTicks(); track tick.x) {
        <text class="axis" [attr.x]="tick.x" [attr.y]="height - 8" text-anchor="middle">{{ tick.label }}</text>
      }

      <path class="area" [attr.d]="areaPath()" [attr.fill]="series" />
      <path class="line" [attr.d]="linePath()" [attr.stroke]="series" />
      @for (point of isolated(); track point.x) {
        <circle class="marker" [attr.cx]="point.x" [attr.cy]="point.y" r="4" [attr.fill]="series" />
      }

      @if (last(); as end) {
        <circle class="marker" [attr.cx]="end.x" [attr.cy]="end.y" r="4" [attr.fill]="series" />
        <text class="end-label" [attr.x]="end.x + 10" [attr.y]="end.y" dominant-baseline="middle">{{ formatMs(end.bucket.medianMs!) }}</text>
      }

      @if (activePoint(); as point) {
        <line class="crosshair" [attr.x1]="point.x" [attr.x2]="point.x" [attr.y1]="margin.top" [attr.y2]="height - margin.bottom" />
        @if (point.y !== null) {
          <circle class="marker" [attr.cx]="point.x" [attr.cy]="point.y" r="5" [attr.fill]="series" />
        }
      }

      <rect
        class="hit"
        [attr.x]="margin.left"
        [attr.y]="margin.top"
        [attr.width]="plotWidth()"
        [attr.height]="height - margin.top - margin.bottom"
        (pointermove)="onPointer($event)"
        (pointerleave)="active.set(null)"
      />
    </svg>

    @if (activePoint(); as point) {
      <div class="tooltip glass" [style.left.px]="tooltipLeft(point.x)" [style.top.px]="margin.top">
        <div class="value">{{ point.bucket.medianMs === null ? '—' : formatMs(point.bucket.medianMs) }}</div>
        <div class="label">
          <span class="key" [style.background]="series"></span>{{ i18n.time(point.bucket.startUtc, multiDay()) }}
        </div>
        <div class="label">{{ i18n.number(point.bucket.runs) }} {{ i18n.t('health.runs') }}</div>
        @if (point.bucket.maxMs !== null) {
          <div class="label">max {{ formatMs(point.bucket.maxMs) }}</div>
        }
      </div>
    }
  `,
  styles: `
    :host {
      position: relative;
      display: block;
      outline: none;
      border-radius: 12px;
    }

    :host(:focus-visible) {
      box-shadow: 0 0 0 2px var(--cyan);
    }

    svg {
      display: block;
      overflow: visible;
    }

    .grid {
      stroke: rgba(255, 255, 255, 0.07);
      stroke-width: 1;
    }

    .axis {
      font-size: 11px;
      fill: var(--text-muted);
      font-variant-numeric: tabular-nums;
    }

    .area {
      opacity: 0.1;
    }

    .line {
      fill: none;
      stroke-width: 2;
      stroke-linejoin: round;
      stroke-linecap: round;
    }

    /* Anneau de 2 px couleur surface : le point reste lisible sur la courbe. */
    .marker {
      stroke: #12152a;
      stroke-width: 2;
    }

    .end-label {
      font-size: 12px;
      font-weight: 600;
      fill: var(--text);
    }

    .crosshair {
      stroke: rgba(255, 255, 255, 0.35);
      stroke-width: 1;
    }

    .hit {
      fill: transparent;
      cursor: crosshair;
    }

    .tooltip {
      position: absolute;
      pointer-events: none;
      min-width: 130px;
      padding: 10px 12px;
      border-radius: 12px;
      background: rgba(10, 13, 31, 0.85);
      font-size: 12px;
      z-index: 2;
    }

    .value {
      font-size: 16px;
      font-weight: 650;
      color: var(--text);
    }

    .label {
      display: flex;
      align-items: center;
      gap: 6px;
      color: var(--text-muted);
    }

    /* Clé de série en trait court, pas en pavé. */
    .key {
      width: 12px;
      height: 2px;
      border-radius: 1px;
    }
  `,
})
export class DurationChart {
  protected readonly i18n = inject(I18nService);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);

  readonly buckets = input.required<HealthBucket[]>();

  protected readonly series = SERIES;
  protected readonly height = HEIGHT;
  protected readonly margin = MARGIN;
  protected readonly width = signal(640);
  protected readonly active = signal<number | null>(null);

  protected readonly plotWidth = computed(() => Math.max(10, this.width() - MARGIN.left - MARGIN.right));

  private readonly maxValue = computed(() => {
    const values = this.buckets().map((b) => b.medianMs ?? 0);
    return niceCeil(Math.max(1, ...values) * 1.15);
  });

  private readonly points = computed<Point[]>(() => {
    const buckets = this.buckets();
    const step = buckets.length > 1 ? this.plotWidth() / (buckets.length - 1) : 0;
    const plotHeight = HEIGHT - MARGIN.top - MARGIN.bottom;
    return buckets.map((bucket, i) => ({
      x: MARGIN.left + step * i,
      y: bucket.medianMs === null ? null : MARGIN.top + plotHeight * (1 - bucket.medianMs / this.maxValue()),
      bucket,
    }));
  });

  protected readonly multiDay = computed(() => {
    const buckets = this.buckets();
    return buckets.length > 1 && Date.parse(buckets.at(-1)!.startUtc) - Date.parse(buckets[0].startUtc) > 86_400_000;
  });

  protected readonly yTicks = computed(() => {
    const max = this.maxValue();
    const plotHeight = HEIGHT - MARGIN.top - MARGIN.bottom;
    return [0, max / 2, max].map((value) => ({
      value,
      y: MARGIN.top + plotHeight * (1 - value / max),
      label: this.formatMs(value),
    }));
  });

  protected readonly xTicks = computed(() => {
    const points = this.points();
    if (points.length === 0) return [];
    const count = Math.min(6, points.length);
    return Array.from({ length: count }, (_, i) => {
      const point = points[Math.round((i * (points.length - 1)) / Math.max(1, count - 1))];
      return { x: point.x, label: this.i18n.time(point.bucket.startUtc, this.multiDay()) };
    });
  });

  /** Tracé coupé là où une tranche n'a aucun cycle (agent arrêté) : on ne relie pas l'absence. */
  protected readonly linePath = computed(() => segments(this.points()).map((run) => 'M' + run.map((p) => `${p.x},${p.y}`).join('L')).join(''));

  protected readonly areaPath = computed(() => {
    const baseline = HEIGHT - MARGIN.bottom;
    return segments(this.points())
      .map((run) => `M${run[0].x},${baseline}L` + run.map((p) => `${p.x},${p.y}`).join('L') + `L${run.at(-1)!.x},${baseline}Z`)
      .join('');
  });

  /** Tranche entourée de tranches vides : un tracé d'un seul point est invisible, on le marque. */
  protected readonly isolated = computed(() => segments(this.points()).filter((run) => run.length === 1).map((run) => run[0]));

  protected readonly last = computed(() => {
    const withValue = this.points().filter((p) => p.y !== null);
    return withValue.at(-1) ?? null;
  });

  protected readonly activePoint = computed(() => {
    const index = this.active();
    return index === null ? null : (this.points()[index] ?? null);
  });

  protected readonly ariaLabel = computed(() => {
    const last = this.last();
    return `${this.i18n.t('health.durationTitle')}${last ? ` : ${this.formatMs(last.bucket.medianMs!)}` : ''}`;
  });

  constructor() {
    // Largeur suivie au pixel près ; sans ResizeObserver (tests, vieux navigateurs), largeur par défaut.
    if (typeof ResizeObserver !== 'undefined') {
      const observer = new ResizeObserver(([entry]) => this.width.set(Math.max(280, Math.floor(entry.contentRect.width))));
      observer.observe(this.host.nativeElement);
      inject(DestroyRef).onDestroy(() => observer.disconnect());
    }
  }

  protected formatMs(value: number): string {
    return value >= 1000 ? `${this.i18n.number(value / 1000, { maximumFractionDigits: 1 })} s` : `${this.i18n.number(Math.round(value))} ms`;
  }

  /** Le repère trouve la tranche la plus proche : on vise une date, pas un trait de 2 px. */
  protected onPointer(event: PointerEvent): void {
    const svg = (event.currentTarget as SVGGraphicsElement).ownerSVGElement!;
    const x = event.clientX - svg.getBoundingClientRect().left;
    const points = this.points();
    let nearest = 0;
    for (let i = 1; i < points.length; i++) {
      if (Math.abs(points[i].x - x) < Math.abs(points[nearest].x - x)) nearest = i;
    }
    this.active.set(nearest);
  }

  protected onKey(event: KeyboardEvent): void {
    const count = this.points().length;
    if (count === 0) return;
    const current = this.active() ?? count - 1;
    if (event.key === 'ArrowLeft') this.active.set(Math.max(0, current - 1));
    else if (event.key === 'ArrowRight') this.active.set(Math.min(count - 1, current + 1));
    else if (event.key === 'Escape') this.active.set(null);
    else return;
    event.preventDefault();
  }

  protected tooltipLeft(x: number): number {
    return x > this.width() - 170 ? x - 150 : x + 12;
  }
}

function segments(points: Point[]): { x: number; y: number }[][] {
  const runs: { x: number; y: number }[][] = [];
  let current: { x: number; y: number }[] = [];
  for (const point of points) {
    if (point.y === null) {
      if (current.length) runs.push(current);
      current = [];
    } else {
      current.push({ x: point.x, y: point.y });
    }
  }
  if (current.length) runs.push(current);
  return runs;
}

/** Plafond « rond » pour l'axe : 1, 2, 2,5 ou 5 × 10^n. */
export function niceCeil(value: number): number {
  const magnitude = 10 ** Math.floor(Math.log10(value));
  const normalized = value / magnitude;
  const step = [1, 2, 2.5, 5, 10].find((s) => normalized <= s) ?? 10;
  return step * magnitude;
}
