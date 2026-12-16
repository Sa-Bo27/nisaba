// Contrats de l'API locale des alertes (JSON camelCase, énumérations en chaînes).

export type AlertSeverity = 'Info' | 'Warning' | 'Critical';

export type RuleCode = 'protectedBranchCommit' | 'sensitiveFile' | 'mergeConflict' | 'collectionFailing' | 'highRiskChange';

export interface AlertRecord {
  id: number;
  repositoryId: number;
  repositoryName: string;
  repositoryPath: string;
  eventId: number | null;
  detectedAtUtc: string;
  rule: RuleCode;
  severity: AlertSeverity;
  key: string;
  values: Record<string, string>;
  acknowledgedAtUtc: string | null;
}

export interface AlertPage {
  items: AlertRecord[];
  nextBefore: number | null;
}

export interface AlertSummary {
  open: number;
  critical: number;
  warning: number;
  info: number;
}

export interface AlertQuery {
  open?: boolean;
  repositoryId?: number;
  rule?: RuleCode;
  severity?: AlertSeverity;
  before?: number;
  limit?: number;
}

/** Règles actives (config.json), en lecture seule. */
export interface RuleSet {
  protectedBranchesEnabled: boolean;
  protectedBranches: string[];
  sensitiveFilesEnabled: boolean;
  sensitivePatterns: string[];
  mergeConflictsEnabled: boolean;
  collectionFailuresEnabled: boolean;
  collectionFailureMinutes: number;
  highRiskEnabled: boolean;
}
