import { Component, computed, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AgentStatusService } from '../../core/agent/agent-status.service';
import { commitBody, commitSubject, eventDetail, eventTone, shortSha } from './event-format';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { EventRecord } from './event.models';
import { RiskBadge } from '../risk/risk-badge';
import { RiskPanel } from '../risk/risk-panel';

interface DayGroup {
  day: string;
  events: EventRecord[];
}

/** Frise d'événements lumineuse, partagée par le tableau de bord, l'écran Événements et le détail d'un dépôt. */
@Component({
  selector: 'app-event-timeline',
  imports: [RouterLink, TranslatePipe, RiskBadge, RiskPanel],
  template: `
    @for (group of groups(); track group.day) {
      @if (groupByDay()) {
        <h3 class="day">{{ group.day }}</h3>
      }
      <ol class="timeline">
        @for (event of group.events; track event.id) {
          <li [class]="tone(event)">
            <span class="node" aria-hidden="true"></span>
            <div class="event">
              <div class="event-head">
                <span class="badge">{{ 'eventType.' + event.type | t }}</span>
                @if (event.risk; as risk) {
                  <app-risk-badge [level]="risk.level" [score]="risk.score" />
                }
                @if (showRepository()) {
                  <a class="repo" [routerLink]="['/repositories', event.repositoryId]">{{ event.repositoryName }}</a>
                }
                <time class="when muted" [attr.datetime]="event.detectedAtUtc" [title]="i18n.dateTime(event.detectedAtUtc)">
                  {{ groupByDay() ? i18n.time(event.detectedAtUtc) : i18n.relative(event.detectedAtUtc, agent.now()) }}
                </time>
              </div>
              <div class="event-detail mono" [title]="event.summary">{{ detail(event) }}</div>
              @if (groupByDay() && event.risk && event.risk.level !== 'Low') {
                <details class="risk-detail">
                  <summary>{{ 'risk.commitTitle' | t }}</summary>
                  <app-risk-panel [risk]="event.risk" [compact]="true" />
                </details>
              }
              @if (event.commits?.commits?.length) {
                <details class="commits" [open]="groupByDay()">
                  <summary>{{ i18n.plural('commits.count', event.commits!.commits.length) }}</summary>
                  <ol>
                    @for (commit of event.commits!.commits; track commit.sha) {
                      <li>
                        <div class="commit-head">
                          <code class="sha" [title]="commit.sha">{{ shortSha(commit.sha) }}</code>
                          <span class="subject">{{ subject(commit) }}</span>
                        </div>
                        <div class="commit-meta muted">
                          {{ commit.author }} ·
                          <time [attr.datetime]="commit.authoredAtUtc" [title]="i18n.dateTime(commit.authoredAtUtc)">
                            {{ i18n.relative(commit.authoredAtUtc, agent.now()) }}
                          </time>
                        </div>
                        @if (body(commit); as text) {
                          <pre class="body">{{ text }}</pre>
                        }
                      </li>
                    }
                  </ol>
                  @if (event.commits!.truncated) {
                    <p class="truncated muted">{{ i18n.t('commits.truncated', { count: event.commits!.commits.length }) }}</p>
                  }
                </details>
              }
            </div>
          </li>
        }
      </ol>
    }
  `,
  styles: `
    :host {
      display: block;
    }

    .day {
      margin: 18px 0 6px;
      font-size: var(--fs-sm);
      font-weight: 600;
      letter-spacing: var(--tracking-caps);
      text-transform: uppercase;
      color: var(--text-muted);

      &:first-child {
        margin-top: 0;
      }
    }

    .timeline {
      list-style: none;
      margin: 0;
      padding: 0;
      position: relative;

      &::before {
        content: '';
        position: absolute;
        left: 5px;
        top: 8px;
        bottom: 8px;
        width: 1px;
        background: linear-gradient(var(--cyan), color-mix(in srgb, var(--violet) 20%, transparent));
        opacity: 0.4;
      }

      /* Enfants directs seulement : la liste des commits imbriquée garde un affichage en bloc. */
      > li {
        position: relative;
        display: flex;
        gap: 16px;
        padding: 8px 0;
      }
    }

    .node {
      flex: none;
      width: 11px;
      height: 11px;
      margin-top: 6px;
      border-radius: 50%;
      background: var(--bg-0);
      border: 2px solid var(--tone);
      box-shadow: 0 0 8px color-mix(in srgb, var(--tone) 60%, transparent);
    }

    .event {
      min-width: 0;
      flex: 1;
    }

    .event-head {
      display: flex;
      align-items: center;
      gap: 10px;
      flex-wrap: wrap;
    }

    .repo {
      font-weight: 500;
      color: var(--text);
      text-decoration: none;

      &:hover {
        color: var(--cyan);
      }
    }

    .when {
      margin-left: auto;
      font-size: var(--fs-sm);
    }

    .risk-detail {
      margin-top: 8px;
      font-size: var(--fs-md);

      summary {
        width: fit-content;
        cursor: pointer;
        color: var(--warn);
      }

      app-risk-panel {
        margin-top: 8px;
        padding: 10px 12px;
        border-radius: var(--radius-md);
        background: var(--surface-sunken);
      }
    }

    .commits {
      margin-top: 8px;
      font-size: var(--fs-md);

      summary {
        width: fit-content;
        cursor: pointer;
        color: var(--violet);
        list-style-position: inside;
      }

      ol {
        list-style: none;
        margin: 8px 0 0;
        padding: 0 0 0 12px;
        border-left: 1px solid color-mix(in srgb, var(--violet) 35%, transparent);
      }

      li {
        padding: 6px 0;
      }
    }

    .commit-head {
      display: flex;
      align-items: baseline;
      gap: 8px;
    }

    .sha {
      flex: none;
      color: var(--violet);
    }

    .subject {
      font-weight: 500;
    }

    .commit-meta {
      font-size: var(--fs-sm);
    }

    /* Corps du message tel qu'écrit (retours à la ligne conservés), texte échappé par Angular. */
    .body {
      margin: 6px 0 0;
      padding: 8px 10px;
      border-radius: var(--radius-md);
      background: var(--surface-sunken);
      font-family: var(--font-mono);
      font-size: var(--fs-sm);
      color: var(--text-muted);
      white-space: pre-wrap;
      overflow-wrap: anywhere;
      max-height: 240px;
      overflow: auto;
    }

    .truncated {
      margin: 6px 0 0;
      font-size: var(--fs-sm);
    }

    .event-detail {
      margin-top: 4px;
      font-size: var(--fs-md);
      color: var(--text-muted);
      overflow: hidden;
      text-overflow: ellipsis;
      white-space: nowrap;
    }
  `,
})
export class EventTimeline {
  protected readonly i18n = inject(I18nService);
  protected readonly agent = inject(AgentStatusService);

  readonly events = input.required<EventRecord[]>();
  readonly showRepository = input(true);
  /**
   * Chronologie longue (écran Événements, détail d'un dépôt) : regroupement par jour, heure exacte,
   * commits dépliés. Sinon (tableau de bord) : « il y a… » et commits repliés.
   */
  readonly groupByDay = input(false);

  protected readonly groups = computed<DayGroup[]>(() => {
    const events = this.events();
    if (!this.groupByDay()) {
      return [{ day: '', events }];
    }

    // Recalculé aussi quand la langue change (libellés « Aujourd'hui » / « Today »).
    this.i18n.language();
    const groups: DayGroup[] = [];
    for (const event of events) {
      const day = this.i18n.day(event.detectedAtUtc, this.agent.now());
      const last = groups.at(-1);
      if (last?.day === day) {
        last.events.push(event);
      } else {
        groups.push({ day, events: [event] });
      }
    }
    return groups;
  });

  protected tone(event: EventRecord): string {
    return eventTone(event.type);
  }

  protected readonly shortSha = shortSha;
  protected readonly subject = commitSubject;
  protected readonly body = commitBody;

  protected detail(event: EventRecord): string {
    return eventDetail(event, this.i18n);
  }
}
