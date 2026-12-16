// Contrats de l'API locale des dépôts (JSON camelCase, énumérations en chaînes).

import { EventType } from '../events/event.models';
import { RiskAssessment, RiskLevel } from '../risk/risk.models';

export type FileChangeKind = 'Modified' | 'Added' | 'Deleted' | 'Renamed' | 'Untracked' | 'Conflicted';

export interface RepositorySummary {
  id: number;
  path: string;
  displayName: string;
  firstSeenUtc: string;
  lastSeenUtc: string;
  isEnabled: boolean;
  lastSnapshotUtc: string | null;
  branch: string | null;
  headCommit: string | null;
  isDetached: boolean;
  pendingChanges: number;
  eventCount: number;
  lastEventUtc: string | null;
  lastEventType: EventType | null;
  isMonitored: boolean;
  /** Risque des changements en cours, s'il a été évalué. */
  pendingRiskScore: number | null;
  pendingRiskLevel: RiskLevel | null;
}

export interface FileFingerprint {
  size: number;
  lastWriteUtc: string;
}

export interface StatusEntry {
  path: string;
  kind: FileChangeKind;
  originalPath: string | null;
  fingerprint: FileFingerprint | null;
}

export interface RepositoryDetail {
  repository: RepositorySummary;
  entries: StatusEntry[];
  risk: RiskAssessment | null;
}
