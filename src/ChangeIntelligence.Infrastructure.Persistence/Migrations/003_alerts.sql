-- Alertes produites par les règles (V0.3). Une alerte reste « ouverte » tant qu'elle n'est pas acquittée ;
-- tant qu'une alerte de même dépôt, règle et clé est ouverte, une nouvelle n'est pas créée.
CREATE TABLE Alert (
    Id                INTEGER PRIMARY KEY,
    RepositoryId      INTEGER NOT NULL REFERENCES Repository (Id) ON DELETE CASCADE,
    EventId           INTEGER REFERENCES ChangeEvent (Id) ON DELETE SET NULL,
    DetectedAtUtc     TEXT    NOT NULL,
    Rule              TEXT    NOT NULL,
    Severity          TEXT    NOT NULL,
    Key               TEXT    NOT NULL,
    ValuesJson        TEXT    NOT NULL,
    AcknowledgedAtUtc TEXT
);

CREATE INDEX IX_Alert_Open ON Alert (RepositoryId, Rule, Key) WHERE AcknowledgedAtUtc IS NULL;
CREATE INDEX IX_Alert_Detected ON Alert (DetectedAtUtc);
