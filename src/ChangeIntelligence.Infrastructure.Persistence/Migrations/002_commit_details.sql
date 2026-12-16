-- Détail des commits d'un événement NewCommit : sha, auteur (nom seul), date, message complet.
-- JSON, au plus 20 commits par événement ; null pour les autres types d'événements.
ALTER TABLE ChangeEvent ADD COLUMN CommitsJson TEXT;
