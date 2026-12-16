// Contrats de l'API locale de l'analyse de risque (JSON camelCase, énumérations en chaînes).

export type RiskLevel = 'Low' | 'Medium' | 'High';

export type ChangeSetKind = 'Commit' | 'WorkingTree';

/** Une raison du score : code traduit par l'interface, valeurs, points. */
export interface RiskFactor {
  code: 'size' | 'breadth' | 'category' | 'binary' | 'massDeletion' | 'noTests' | 'protectedBranch';
  points: number;
  values: Record<string, string>;
}

export interface ImpactedArea {
  area: string;
  files: number;
  added: number;
  deleted: number;
}

export interface ImpactedFile {
  path: string;
  added: number | null;
  deleted: number | null;
  categories: string[];
  originalPath: string | null;
}

/** Analyse déterministe du risque (V0.4) : score 0–100, niveau, raisons, zones et fichiers impactés. */
export interface RiskAssessment {
  kind: ChangeSetKind;
  score: number;
  level: RiskLevel;
  files: number;
  added: number;
  deleted: number;
  factors: RiskFactor[];
  areas: ImpactedArea[];
  impactedFiles: ImpactedFile[];
}

export interface RiskProfileResponse {
  enabled: boolean;
  profile: {
    categories: { name: string; weight: number; patterns: string[] }[];
    mediumThreshold: number;
    highThreshold: number;
  };
}
