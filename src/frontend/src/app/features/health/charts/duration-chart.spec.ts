import { TestBed } from '@angular/core/testing';
import { HealthBucket } from '../health.models';
import { DurationChart, niceCeil } from './duration-chart';

const bucket = (minute: number, medianMs: number | null): HealthBucket => ({
  startUtc: new Date(Date.UTC(2026, 9, 29, 10, minute)).toISOString(),
  runs: medianMs === null ? 0 : 3,
  medianMs,
  maxMs: medianMs,
  failed: 0,
  partial: 0,
  cancelled: 0,
});

describe('niceCeil', () => {
  it('arrondit l’axe à une valeur ronde', () => {
    expect(niceCeil(87)).toBe(100);
    expect(niceCeil(112)).toBe(200);
    expect(niceCeil(230)).toBe(250);
    expect(niceCeil(0.8)).toBe(1);
  });
});

describe('DurationChart', () => {
  it('coupe la courbe là où une tranche n’a aucun cycle et étiquette la dernière valeur', async () => {
    const fixture = TestBed.createComponent(DurationChart);
    fixture.componentRef.setInput('buckets', [bucket(0, 90), bucket(10, 110), bucket(20, null), bucket(30, 100), bucket(40, 95)]);
    await fixture.whenStable();

    const element = fixture.nativeElement as HTMLElement;
    const line = element.querySelector('path.line')!.getAttribute('d')!;
    expect(line.match(/M/g)?.length).toBe(2);
    expect(element.querySelector('text.end-label')?.textContent?.replace(/\s/g, ' ')).toBe('95 ms');
  });

  it('se navigue au clavier', async () => {
    const fixture = TestBed.createComponent(DurationChart);
    fixture.componentRef.setInput('buckets', [bucket(0, 90), bucket(10, 110)]);
    await fixture.whenStable();
    const host = fixture.nativeElement as HTMLElement;

    host.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowLeft' }));
    await fixture.whenStable();

    expect(host.querySelector('.tooltip .value')?.textContent?.replace(/\s/g, ' ').trim()).toBe('90 ms');
  });
});
