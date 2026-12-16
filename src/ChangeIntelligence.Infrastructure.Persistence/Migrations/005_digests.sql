-- Rapports d'activité (V0.5) : brouillon rédigé par le modèle local puis corrigé par l'utilisateur, avant export
-- vers son client mail. Seul le texte du rapport est conservé : le prompt n'est gardé que sous forme d'empreinte
-- (PromptHash), aucun diff ni contenu de fichier n'est stocké. Purgés après la durée de conservation (digest.retentionDays).
CREATE TABLE Digest (
    Id                INTEGER PRIMARY KEY,
    CreatedAtUtc      TEXT    NOT NULL,
    FromUtc           TEXT    NOT NULL,
    ToUtc             TEXT    NOT NULL,
    RepositoryIdsJson TEXT    NOT NULL,
    Language          TEXT    NOT NULL,
    Model             TEXT    NOT NULL,
    IncludedCode      INTEGER NOT NULL CHECK (IncludedCode IN (0, 1)),
    PromptHash        TEXT    NOT NULL,
    PromptBytes       INTEGER NOT NULL,
    Status            TEXT    NOT NULL,
    DraftJson         TEXT,
    Error             TEXT,
    DurationMs        INTEGER NOT NULL,
    EditedAtUtc       TEXT,
    ExportedAtUtc     TEXT,
    RecipientCount    INTEGER NOT NULL DEFAULT 0
);

CREATE INDEX IX_Digest_Created ON Digest (CreatedAtUtc);

-- Étapes du workflow (un résumé par dépôt, la synthèse) : durée et issue, sans contenu.
CREATE TABLE DigestStep (
    Id           INTEGER PRIMARY KEY,
    DigestId     INTEGER NOT NULL REFERENCES Digest (Id) ON DELETE CASCADE,
    RepositoryId INTEGER,
    Role         TEXT    NOT NULL,
    State        TEXT    NOT NULL,
    DurationMs   INTEGER NOT NULL,
    Error        TEXT
);

CREATE INDEX IX_DigestStep_Digest ON DigestStep (DigestId);

-- Adresses déjà utilisées, proposées pour les mêmes dépôts ; supprimables depuis l'interface.
CREATE TABLE Recipient (
    Id          INTEGER PRIMARY KEY,
    Address     TEXT    NOT NULL UNIQUE COLLATE NOCASE,
    LastUsedUtc TEXT    NOT NULL
);

CREATE TABLE RecipientRepository (
    RecipientId  INTEGER NOT NULL REFERENCES Recipient (Id) ON DELETE CASCADE,
    RepositoryId INTEGER NOT NULL REFERENCES Repository (Id) ON DELETE CASCADE,
    LastUsedUtc  TEXT    NOT NULL,
    PRIMARY KEY (RecipientId, RepositoryId)
);
