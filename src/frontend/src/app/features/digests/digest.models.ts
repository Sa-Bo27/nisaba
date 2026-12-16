// Contrats des rapports d'activité (V0.5) : aperçu, génération en arrière-plan, brouillon, export.

import { RiskLevel } from '../risk/risk.models';

export type DigestLanguage = 'Fr' | 'En';
export type DigestStatus = 'Draft' | 'Failed' | 'Exported';
export type DigestStepState = 'Pending' | 'Running' | 'Succeeded' | 'Failed' | 'Skipped';
export type DigestJobState = 'Queued' | 'Running' | 'Succeeded' | 'Failed' | 'Cancelled';
export type ExclusionReason = 'Sensitive' | 'Binary' | 'TooLarge' | 'BudgetExceeded' | 'Untracked';

export interface DigestPeriod {
  fromUtc: string;
  toUtc: string;
}

/** Chiffres calculés par l'agent à partir de l'historique (jamais par le modèle). */
export interface DigestStatistics {
  commits: number;
  authors: string[];
  files: number;
  added: number;
  deleted: number;
  maxRisk: RiskLevel | null;
  commitsTruncated: boolean;
}

export interface AiExclusion {
  path: string;
  reason: ExclusionReason;
}

/** Texte exact envoyé au modèle pour un dépôt. */
export interface PreviewRepository {
  repositoryId: number;
  repositoryName: string;
  text: string;
  statistics: DigestStatistics;
  excluded: AiExclusion[];
  codeBytes: number;
  codeUnavailable: boolean;
}

export interface DigestPreview {
  id: string;
  createdAtUtc: string;
  expiresAtUtc: string;
  request: { period: DigestPeriod; repositoryIds: number[]; includeCode: boolean; language: DigestLanguage };
  model: string;
  repositories: PreviewRepository[];
  emptyRepositories: string[];
  totalBytes: number;
  promptHash: string;
  overviewPlanned: boolean;
  /** Réessai d'un dépôt dans un rapport existant ; null pour un nouveau rapport. */
  retry?: { digestId: number; repositoryId: number } | null;
}

/** Valeurs de départ d'un nouveau rapport (ex. refaire un rapport existant dans une autre langue). */
export interface DigestDraftRequest {
  from: string;
  to: string;
  repositoryIds: number[];
  includeCode: boolean;
  language: 'fr' | 'en';
}

export interface DigestPreviewRequest {
  from: string;
  to: string;
  repositoryIds: number[];
  includeCode: boolean;
  language: 'fr' | 'en';
}

export interface DigestJobStep {
  /** null : synthèse globale. */
  repositoryId: number | null;
  name: string;
  state: DigestStepState;
  error: string | null;
  durationMs: number;
}

export interface DigestJob {
  id: string;
  state: DigestJobState;
  createdAtUtc: string;
  startedAtUtc: string | null;
  finishedAtUtc: string | null;
  steps: DigestJobStep[];
  digestId: number | null;
  error: string | null;
  /** Rapport dont un dépôt est réessayé. */
  retryOf?: number | null;
}

export interface DigestSection {
  repositoryId: number;
  repositoryName: string;
  summary: string;
  highlights: string[];
  attention: string[];
  statistics: DigestStatistics;
  /** false : le modèle n'a pas pu résumer ce dépôt, le texte est à compléter. */
  generated: boolean;
}

export interface DigestDraft {
  subject: string;
  overview: string;
  sections: DigestSection[];
}

export interface DigestStepRecord {
  repositoryId: number | null;
  role: string;
  state: DigestStepState;
  durationMs: number;
  error: string | null;
}

export interface DigestRecord {
  id: number;
  createdAtUtc: string;
  period: DigestPeriod;
  repositoryIds: number[];
  language: DigestLanguage;
  model: string;
  includedCode: boolean;
  promptHash: string;
  promptBytes: number;
  status: DigestStatus;
  draft: DigestDraft | null;
  error: string | null;
  durationMs: number;
  editedAtUtc: string | null;
  exportedAtUtc: string | null;
  recipientCount: number;
  steps: DigestStepRecord[] | null;
}

export interface DigestListItem {
  id: number;
  createdAtUtc: string;
  period: DigestPeriod;
  repositoryNames: string[];
  status: DigestStatus;
  subject: string | null;
  includedCode: boolean;
  exportedAtUtc: string | null;
  recipientCount: number;
}

export interface SectionEdit {
  repositoryId: number;
  summary: string;
  highlights: string[];
  attention: string[];
}

export interface RecipientSuggestion {
  id: number;
  address: string;
  lastUsedUtc: string;
}

export interface AiStatus {
  enabled: boolean;
  model: string;
  endpoint: string;
  reachable: boolean;
  modelInstalled: boolean;
  error: string | null;
}

export interface EmailExportResult {
  fileName: string;
  opened: boolean;
}

/** Adresse simple « nom@domaine.ext » ; l'agent refait une validation stricte. */
export function isValidEmail(address: string): boolean {
  return /^[^\s@<>()[\]\\,;:"]+@[^\s@<>()[\]\\,;:"]+\.[^\s@<>()[\]\\,;:".]+$/.test(address) && address.length <= 254;
}

/** Sépare une saisie ou un collage (« a@b.fr; c@d.fr, e@f.fr ») en adresses. */
export function splitAddresses(text: string): string[] {
  return text
    .split(/[\s,;]+/)
    .map((a) => a.trim().replace(/^<|>$/g, ''))
    .filter((a) => a.length > 0);
}

/** Une ligne = un élément de liste (faits marquants, points d'attention). */
export function linesToItems(text: string): string[] {
  return text
    .split('\n')
    .map((line) => line.replace(/^\s*[-•*]\s*/, '').trim())
    .filter((line) => line.length > 0);
}
