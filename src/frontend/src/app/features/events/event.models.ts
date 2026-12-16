// Contrats de l'API locale des événements (JSON camelCase, énumérations en chaînes).

import { RiskAssessment } from '../risk/risk.models';

export type EventType =
  | 'FirstObserved'
  | 'NewCommit'
  | 'BranchChanged'
  | 'FileAdded'
  | 'FileModified'
  | 'FileDeleted'
  | 'FileRenamed'
  | 'FileUntracked'
  | 'FileConflicted'
  | 'FileReverted'
  | 'BecameClean'
  | 'ProbeFailed';

export const EVENT_TYPES: readonly EventType[] = [
  'FirstObserved',
  'NewCommit',
  'BranchChanged',
  'FileAdded',
  'FileModified',
  'FileDeleted',
  'FileRenamed',
  'FileUntracked',
  'FileConflicted',
  'FileReverted',
  'BecameClean',
  'ProbeFailed',
];

/** Commit arrivé avec un nouveau HEAD : auteur (nom seul), date, message complet. */
export interface CommitInfo {
  sha: string;
  author: string;
  authoredAtUtc: string;
  message: string;
}

export interface CommitLog {
  commits: CommitInfo[];
  /** Plus de commits que la limite de l'agent (20) : seuls les plus récents sont présents. */
  truncated: boolean;
}

export interface EventRecord {
  id: number;
  repositoryId: number;
  repositoryName: string;
  repositoryPath: string;
  detectedAtUtc: string;
  type: EventType;
  summary: string;
  beforeValue: string | null;
  afterValue: string | null;
  filePath: string | null;
  commits: CommitLog | null;
  risk: RiskAssessment | null;
}

export interface EventPage {
  items: EventRecord[];
  nextBefore: number | null;
}

export interface EventQuery {
  repositoryId?: number;
  types?: EventType[];
  since?: string;
  until?: string;
  search?: string;
  before?: number;
  limit?: number;
}
