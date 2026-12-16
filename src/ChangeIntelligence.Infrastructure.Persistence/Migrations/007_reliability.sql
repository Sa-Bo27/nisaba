-- V1.0 : métriques de fiabilité locales (D29). Rien ne quitte le poste ; aucun contenu de fichier.

-- Une ligne par exécution de l'agent. EndReason NULL = session en cours (ou arrêt non propre pas encore constaté).
CREATE TABLE AgentSession (
    Id                INTEGER PRIMARY KEY,
    Version           TEXT    NOT NULL,
    StartedAtUtc      TEXT    NOT NULL,
    LastHeartbeatUtc  TEXT    NOT NULL,
    EndedAtUtc        TEXT,
    EndReason         TEXT    CHECK (EndReason IN ('Clean', 'Unclean')),
    CHECK ((EndReason IS NULL) = (EndedAtUtc IS NULL))
);

CREATE INDEX IX_AgentSession_Started ON AgentSession (StartedAtUtc);

-- Collectes agrégées par heure et par dépôt (HourUtc = début de l'heure).
CREATE TABLE RepositoryHealthHour (
    RepositoryId  INTEGER NOT NULL REFERENCES Repository (Id) ON DELETE CASCADE,
    HourUtc       TEXT    NOT NULL,
    Probes        INTEGER NOT NULL CHECK (Probes > 0),
    Failures      INTEGER NOT NULL CHECK (Failures BETWEEN 0 AND Probes),
    TimedOut      INTEGER NOT NULL CHECK (TimedOut BETWEEN 0 AND Failures),
    TotalMs       REAL    NOT NULL,
    MaxMs         REAL    NOT NULL,
    PRIMARY KEY (RepositoryId, HourUtc)
) WITHOUT ROWID;

CREATE INDEX IX_RepositoryHealthHour_Hour ON RepositoryHealthHour (HourUtc);

-- Relevé quotidien du volume de l'historique.
CREATE TABLE StorageSample (
    DateUtc        TEXT    PRIMARY KEY,
    DatabaseBytes  INTEGER NOT NULL,
    Snapshots      INTEGER NOT NULL,
    Events         INTEGER NOT NULL,
    Runs           INTEGER NOT NULL
);
