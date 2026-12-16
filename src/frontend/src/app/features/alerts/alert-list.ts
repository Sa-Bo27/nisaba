import { Component, inject, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { SEVERITY_ICONS, alertDetail, alertTitle } from './alert-format';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { AlertRecord } from './alert.models';

/** Liste d'alertes : gravité (icône + libellé), règle, détail, dépôt, date, acquittement. */
@Component({
  selector: 'app-alert-list',
  imports: [RouterLink, TranslatePipe],
  template: `
    <ul class="alerts">
      @for (alert of alerts(); track alert.id) {
        <li [class]="'alert sev-' + alert.severity.toLowerCase()" [class.done]="alert.acknowledgedAtUtc !== null">
          <span class="icon" aria-hidden="true">{{ icons[alert.severity] }}</span>
          <div class="body">
            <div class="head">
              <span class="severity">{{ 'severity.' + alert.severity | t }}</span>
              <span class="title">{{ title(alert) }}</span>
              <a class="repo" [routerLink]="['/repositories', alert.repositoryId]">{{ alert.repositoryName }}</a>
              <time class="when muted" [attr.datetime]="alert.detectedAtUtc" [title]="i18n.dateTime(alert.detectedAtUtc)">
                {{ i18n.relative(alert.detectedAtUtc, agent.now()) }}
              </time>
            </div>
            <div class="detail mono">{{ detail(alert) }}</div>
            @if (alert.acknowledgedAtUtc; as acknowledged) {
              <div class="acknowledged muted">{{ 'alerts.acknowledgedAt' | t: { time: i18n.relative(acknowledged, agent.now()) } }}</div>
            }
          </div>
          @if (alert.acknowledgedAtUtc === null && acknowledgeable()) {
            <button type="button" class="ack" (click)="acknowledge.emit(alert)">{{ 'alerts.acknowledge' | t }}</button>
          }
        </li>
      }
    </ul>
  `,
  styles: `
    .alerts {
      list-style: none;
      margin: 0;
      padding: 0;
      display: flex;
      flex-direction: column;
      gap: 10px;
    }

    /* Palette de statuts réservée : critique / attention / info. */
    .sev-critical { --sev: #d03b3b; }
    .sev-warning { --sev: #fab219; }
    .sev-info { --sev: #6b7190; }

    .alert {
      display: flex;
      align-items: flex-start;
      gap: 14px;
      padding: 12px 14px;
      border-radius: 14px;
      background: color-mix(in srgb, var(--sev) 8%, rgba(0, 0, 0, 0.2));
      border: 1px solid color-mix(in srgb, var(--sev) 35%, transparent);
      transition: opacity 0.2s;

      &.done {
        opacity: 0.55;
        border-color: var(--glass-border);
        background: rgba(0, 0, 0, 0.15);
      }
    }

    .icon {
      flex: none;
      display: grid;
      place-items: center;
      width: 22px;
      height: 22px;
      margin-top: 1px;
      border-radius: 6px;
      font-size: 12px;
      font-weight: 700;
      color: #fff;
      background: var(--sev);
      box-shadow: 0 0 12px color-mix(in srgb, var(--sev) 50%, transparent);
    }

    .body {
      flex: 1;
      min-width: 0;
    }

    .head {
      display: flex;
      align-items: baseline;
      gap: 10px;
      flex-wrap: wrap;
    }

    .severity {
      font-size: 11px;
      font-weight: 700;
      letter-spacing: 0.1em;
      text-transform: uppercase;
      color: var(--text-muted);
    }

    .title {
      font-weight: 600;
    }

    .repo {
      color: var(--cyan);
      text-decoration: none;
      font-size: 13px;
    }

    .when {
      margin-left: auto;
      font-size: 12px;
    }

    .detail {
      margin-top: 4px;
      font-size: 12.5px;
      color: var(--text-muted);
      overflow-wrap: anywhere;
    }

    .acknowledged {
      margin-top: 4px;
      font-size: 12px;
    }

    .ack {
      flex: none;
      align-self: center;
      padding: 6px 12px;
      font-size: 12.5px;
    }
  `,
})
export class AlertList {
  protected readonly i18n = inject(I18nService);
  protected readonly agent = inject(AgentStatusService);
  protected readonly icons = SEVERITY_ICONS;

  readonly alerts = input.required<AlertRecord[]>();
  readonly acknowledgeable = input(true);
  readonly acknowledge = output<AlertRecord>();

  protected title(alert: AlertRecord): string {
    return alertTitle(alert, this.i18n);
  }

  protected detail(alert: AlertRecord): string {
    return alertDetail(alert, this.i18n);
  }
}
