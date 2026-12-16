// Contrats de l'API locale de la santé et du rapport d'historique (JSON camelCase, énumérations en chaînes).

import { AgentRunStatus } from '../../core/agent/agent.models';
import { EventType } from '../events/event.models';

export type AttentionCode =
  | 'noRuns'
  | 'lowCoverage'
  | 'failedRuns'
  | 'duplicateFirstObserved'
  | 'rewriteBursts'
  | 'probeFailures';

export interface AttentionItem {
  code: AttentionCode;
  values: Record<string, string | number>;
}

export interface Gap {
  fromUtc: string;
  toUtc: string;
}

export interface RunSummary {
  count: number;
  firstUtc: string;
  lastUtc: string;
  statuses: Partial<Record<AgentRunStatus, number>>;
  medianMs: number | null;
  p95Ms: number | null;
  maxMs: number | null;
  stretchedBySleep: number;
  plausibleMaxSeconds: number;
  repositoryCount: number;
  coverage: number;
  gapThresholdSeconds: number;
  gapCount: number;
  inactiveSeconds: number;
  longestGaps: Gap[];
}

export interface HistoryReport {
  sinceUtc: string;
  untilUtc: string;
  runs: RunSummary | null;
  eventCount: number;
  eventTypes: { type: EventType; count: number }[];
  repositories: {
    path: string;
    name: string;
    total: number;
    commits: number;
    branchChanges: number;
    fileEvents: number;
    failures: number;
    firstObserved: number;
  }[];
  rewriteBursts: { repositoryPath: string; repositoryName: string; filePath: string; count: number }[];
  failures: { detectedAtUtc: string; repositoryPath: string; repositoryName: string; error: string | null }[];
  volumes: { databaseBytes: number; logBytes: number; logFiles: number; lastResourceLine: string | null };
  attention: AttentionItem[];
}

export interface HealthBucket {
  startUtc: string;
  runs: number;
  medianMs: number | null;
  maxMs: number | null;
  failed: number;
  partial: number;
  cancelled: number;
}

export interface HealthTimeline {
  sinceUtc: string;
  untilUtc: string;
  bucketSeconds: number;
  plausibleMaxSeconds: number;
  gapThresholdSeconds: number;
  buckets: HealthBucket[];
  gaps: Gap[];
  totalGaps: number;
}

// Fiabilité (GET /api/reliability?days=) : calculée par l'agent à partir de données locales uniquement.

export type ReliabilityCode = 'uncleanShutdowns' | 'slowCycles' | 'unreliableRepository' | 'largeDatabase';

export interface ReliabilityAttention {
  code: ReliabilityCode;
  values: Record<string, string | number>;
}

export interface RepositoryReliability {
  repositoryId: number;
  name: string;
  probes: number;
  failures: number;
  timedOut: number;
  failureRate: number;
  averageMs: number;
  maxMs: number;
  longestFailingHours: number;
  lastSuccessHourUtc: string | null;
}

export interface StorageSample {
  date: string;
  databaseBytes: number;
  snapshots: number;
  events: number;
  runs: number;
}

export interface ReliabilityReport {
  sinceUtc: string;
  untilUtc: string;
  sessions: {
    starts: number;
    unclean: number;
    medianSessionHours: number | null;
    lastUncleanUtc: string | null;
    currentVersion: string | null;
    runningSinceUtc: string | null;
  };
  cycles: {
    runs: number;
    p50Ms: number;
    p95Ms: number;
    maxMs: number;
    failedRate: number;
    partialRate: number;
    excludedFromDurations: number;
  } | null;
  repositories: RepositoryReliability[];
  storage: { samples: StorageSample[]; currentBytes: number | null; growthBytesPerDay: number | null };
  versions: { fromVersion: string; toVersion: string; atUtc: string }[];
  attention: ReliabilityAttention[];
}

// Stockage (GET /api/storage) : politique de rétention effective et état de la base.

export interface RetentionPolicy {
  eventDays: number;
  snapshotDays: number;
  runDays: number;
  acknowledgedAlertDays: number;
  digestDays: number;
  reliabilityDays: number;
}

export interface StorageInfo {
  policy: RetentionPolicy;
  logDays: number;
  tables: { table: string; rows: number }[];
  volumes: { databaseBytes: number; logBytes: number; logFiles: number; lastResourceLine: string | null };
  lastPurge: { atUtc: string; durationMs: number; deleted: Record<string, number>; failed: boolean; total: number } | null;
  nextPurgeUtc: string | null;
}
