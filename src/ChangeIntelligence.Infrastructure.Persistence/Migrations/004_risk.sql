-- Analyse de risque (V0.4) : évaluation JSON (score, niveau, facteurs, zones et fichiers impactés).
-- Événements NewCommit : risque des commits arrivés. Snapshots : risque des changements en cours.
-- Nombres de lignes calculés par Git ; aucun contenu de fichier n'est stocké.
ALTER TABLE ChangeEvent ADD COLUMN RiskJson TEXT;
ALTER TABLE RepositorySnapshot ADD COLUMN RiskJson TEXT;
