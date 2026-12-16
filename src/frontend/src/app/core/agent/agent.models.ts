// Contrats de l'API locale de l'agent (JSON camelCase, énumérations en chaînes).

import { AlertSummary } from '../../features/alerts/alert.models';

export type AgentRunStatus = 'Succeeded' | 'PartialFailure' | 'Failed' | 'Cancelled';

export interface AgentRun {
  startedAtUtc: string;
  finishedAtUtc: string;
  status: AgentRunStatus;
  repositoryCount: number;
  failureCount: number;
  eventCount: number;
  errorSummary: string | null;
}

export interface StoreStatistics {
  schemaVersion: number;
  repositories: number;
  snapshots: number;
  events: number;
  runs: number;
}

export interface StatusResponse {
  version: string;
  startedAtUtc: string;
  lastDiscoveryUtc: string | null;
  repositoryCount: number;
  scanIntervalSeconds: number;
  lastRun: AgentRun | null;
  database: StoreStatistics;
  alerts: AlertSummary;
  /** Rapports d'activité par IA locale (V0.5). */
  ai?: { enabled: boolean; model: string };
}
