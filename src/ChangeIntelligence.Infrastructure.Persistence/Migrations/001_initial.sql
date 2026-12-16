-- Schéma initial. Dates en UTC, format ISO 8601 (tri lexicographique = tri chronologique).
-- Aucun contenu de fichier, diff, secret ou jeton n'est stocké.

CREATE TABLE Repository (
    Id            INTEGER PRIMARY KEY,
    PathKey       TEXT    NOT NULL UNIQUE,   -- chemin normalisé, en majuscules sous Windows
    Path          TEXT    NOT NULL,
    DisplayName   TEXT    NOT NULL,
    FirstSeenUtc  TEXT    NOT NULL,
    LastSeenUtc   TEXT    NOT NULL,
    IsEnabled     INTEGER NOT NULL DEFAULT 1 CHECK (IsEnabled IN (0, 1))
);

CREATE TABLE RepositorySnapshot (
    Id            INTEGER PRIMARY KEY,
    RepositoryId  INTEGER NOT NULL REFERENCES Repository (Id) ON DELETE CASCADE,
    CapturedAtUtc TEXT    NOT NULL,
    Branch        TEXT,
    HeadCommit    TEXT,
    IsDetached    INTEGER NOT NULL CHECK (IsDetached IN (0, 1)),
    StatusHash    TEXT    NOT NULL,
    EntriesJson   TEXT    NOT NULL           -- chemins, statuts et empreintes (date, taille)
);

CREATE INDEX IX_RepositorySnapshot_Repository_Captured ON RepositorySnapshot (RepositoryId, CapturedAtUtc);

CREATE TABLE ChangeEvent (
    Id            INTEGER PRIMARY KEY,
    RepositoryId  INTEGER NOT NULL REFERENCES Repository (Id) ON DELETE CASCADE,
    DetectedAtUtc TEXT    NOT NULL,
    Type          TEXT    NOT NULL,
    Summary       TEXT    NOT NULL,
    BeforeValue   TEXT,
    AfterValue    TEXT,
    FilePath      TEXT
);

CREATE INDEX IX_ChangeEvent_Repository_Detected ON ChangeEvent (RepositoryId, DetectedAtUtc);
CREATE INDEX IX_ChangeEvent_Detected ON ChangeEvent (DetectedAtUtc);

CREATE TABLE AgentRun (
    Id              INTEGER PRIMARY KEY,
    StartedAtUtc    TEXT    NOT NULL,
    FinishedAtUtc   TEXT    NOT NULL,
    Status          TEXT    NOT NULL,
    RepositoryCount INTEGER NOT NULL,
    FailureCount    INTEGER NOT NULL,
    EventCount      INTEGER NOT NULL,
    ErrorSummary    TEXT
);

CREATE INDEX IX_AgentRun_Started ON AgentRun (StartedAtUtc);
