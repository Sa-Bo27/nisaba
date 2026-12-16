import { Component, DestroyRef, ElementRef, effect, inject, signal, untracked, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, Router } from '@angular/router';
import { Subscription } from 'rxjs';
import { RepositoriesApi } from '../repositories/repositories.api';
import { EventsApi } from './events.api';
import { eventTone } from './event-format';
import { I18nService, TranslatePipe } from '../../core/i18n/i18n.service';
import { RepositorySummary } from '../repositories/repository.models';
import { EVENT_TYPES, EventQuery, EventRecord, EventType } from './event.models';
import { EventTimeline } from './event-timeline';
import { PeriodPicker } from '../../shared/period-picker';

const PAGE_SIZE = 100;
const SEARCH_DEBOUNCE_MS = 300;

/**
 * Chronologie complète : filtres en une rangée (période, dépôt, recherche, types), synchronisés avec
 * l'URL pour pouvoir partager ou recharger une vue ; pages suivantes chargées au défilement.
 */
@Component({
  selector: 'app-events',
  imports: [FormsModule, TranslatePipe, EventTimeline, PeriodPicker],
  templateUrl: './events.html',
  styleUrls: ['../../shared/page.scss', './events.scss'],
})
export class Events {
  private readonly eventsApi = inject(EventsApi);
  private readonly repositoriesApi = inject(RepositoriesApi);
  private readonly router = inject(Router);
  protected readonly i18n = inject(I18nService);

  protected readonly allTypes = EVENT_TYPES;
  protected readonly eventTone = eventTone;

  protected readonly hours = signal<number | null>(24);
  protected readonly repositoryId = signal<number | null>(null);
  protected readonly types = signal<ReadonlySet<EventType>>(new Set());
  protected readonly searchInput = signal('');
  private readonly search = signal('');

  protected readonly repositories = signal<RepositorySummary[]>([]);
  protected readonly events = signal<EventRecord[] | null>(null);
  protected readonly nextBefore = signal<number | null>(null);
  protected readonly loading = signal(false);

  private readonly sentinel = viewChild<ElementRef<HTMLElement>>('sentinel');
  private request?: Subscription;

  constructor() {
    this.readUrl();

    this.repositoriesApi.repositories().subscribe({ next: (repositories) => this.repositories.set(repositories), error: () => undefined });

    // Recherche appliquée après une courte pause de frappe.
    effect((onCleanup) => {
      const value = this.searchInput();
      const timer = setTimeout(() => this.search.set(value.trim()), SEARCH_DEBOUNCE_MS);
      onCleanup(() => clearTimeout(timer));
    });

    // Tout changement de filtre recharge la première page et met l'URL à jour.
    effect(() => {
      const query = this.query();
      untracked(() => {
        this.writeUrl();
        this.reload(query);
      });
    });

    // Page suivante quand le bas de la liste devient visible (sinon, le bouton « Charger plus » reste disponible).
    const observer =
      typeof IntersectionObserver === 'undefined'
        ? null
        : new IntersectionObserver((entries) => entries.some((entry) => entry.isIntersecting) && this.loadMore(), {
            rootMargin: '400px',
          });
    effect(() => {
      const element = this.sentinel()?.nativeElement;
      observer?.disconnect();
      if (element) {
        observer?.observe(element);
      }
    });
    inject(DestroyRef).onDestroy(() => {
      observer?.disconnect();
      this.request?.unsubscribe();
    });
  }

  protected toggleType(type: EventType): void {
    this.types.update((current) => {
      const next = new Set(current);
      if (!next.delete(type)) {
        next.add(type);
      }
      return next;
    });
  }

  protected clearFilters(): void {
    this.repositoryId.set(null);
    this.types.set(new Set());
    this.searchInput.set('');
    this.search.set('');
  }

  protected loadMore(): void {
    const before = this.nextBefore();
    if (before === null || this.loading()) {
      return;
    }
    this.fetch({ ...this.query(), before }, true);
  }

  private query(): EventQuery {
    const hours = this.hours();
    return {
      repositoryId: this.repositoryId() ?? undefined,
      types: [...this.types()],
      search: this.search() || undefined,
      since: hours === null ? undefined : new Date(Date.now() - hours * 3_600_000).toISOString(),
      limit: PAGE_SIZE,
    };
  }

  /** Nouveaux filtres : la liste précédente reste affichée (estompée) jusqu'à la réponse. */
  private reload(query: EventQuery): void {
    this.nextBefore.set(null);
    this.fetch(query, false);
  }

  private fetch(query: EventQuery, append: boolean): void {
    this.request?.unsubscribe();
    this.loading.set(true);
    this.request = this.eventsApi.events(query).subscribe({
      next: (page) => {
        this.events.update((events) => (append ? [...(events ?? []), ...page.items] : page.items));
        this.nextBefore.set(page.nextBefore);
        this.loading.set(false);
      },
      error: () => this.loading.set(false),
    });
  }

  private readUrl(): void {
    const params = inject(ActivatedRoute).snapshot.queryParamMap;
    const hours = params.get('hours');
    this.hours.set(hours === 'all' ? null : hours && Number(hours) > 0 ? Number(hours) : 24);
    const repository = Number(params.get('repository'));
    this.repositoryId.set(Number.isInteger(repository) && repository > 0 ? repository : null);
    const types = (params.get('types') ?? '').split(',').filter((t): t is EventType => (EVENT_TYPES as readonly string[]).includes(t));
    this.types.set(new Set(types));
    const search = params.get('q') ?? '';
    this.searchInput.set(search);
    this.search.set(search);
  }

  private writeUrl(): void {
    const types = [...this.types()];
    void this.router.navigate([], {
      replaceUrl: true,
      queryParams: {
        hours: this.hours() === null ? 'all' : this.hours() === 24 ? null : this.hours(),
        repository: this.repositoryId(),
        types: types.length > 0 ? types.join(',') : null,
        q: this.search() || null,
      },
    });
  }
}
