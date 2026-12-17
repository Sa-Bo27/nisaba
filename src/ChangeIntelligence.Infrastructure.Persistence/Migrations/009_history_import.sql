-- V1.3 : import de l'historique Git (D35). Date de l'import, une seule fois par dépôt ; NULL = à importer.
ALTER TABLE Repository ADD COLUMN HistoryImportedAtUtc TEXT;
