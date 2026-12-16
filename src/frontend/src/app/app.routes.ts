import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: 'dashboard' },
  { path: 'dashboard', loadComponent: () => import('./features/dashboard/dashboard').then((m) => m.Dashboard) },
  { path: 'repositories', loadComponent: () => import('./features/repositories/repositories').then((m) => m.Repositories) },
  {
    path: 'repositories/:id',
    loadComponent: () => import('./features/repositories/repository-detail').then((m) => m.RepositoryDetailPage),
  },
  { path: 'events', loadComponent: () => import('./features/events/events').then((m) => m.Events) },
  { path: 'health', loadComponent: () => import('./features/health/health').then((m) => m.Health) },
  { path: 'reports', loadComponent: () => import('./features/digests/reports').then((m) => m.Reports) },
  { path: 'reports/:id', loadComponent: () => import('./features/digests/report-editor').then((m) => m.ReportEditor) },
  { path: 'alerts', loadComponent: () => import('./features/alerts/alerts').then((m) => m.Alerts) },
  { path: '**', redirectTo: 'dashboard' },
];
