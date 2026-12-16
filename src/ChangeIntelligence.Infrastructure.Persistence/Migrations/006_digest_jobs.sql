-- Jobs de génération des rapports (V0.5) : un rapport en cours survit à un redémarrage de l'agent.
-- PreviewJson contient les textes à envoyer au modèle (y compris des extraits de diff si l'utilisateur les a
-- demandés) : il n'est conservé que tant que le job n'est pas terminé, puis effacé (NULL). Jobs terminés
-- supprimés après un jour.
CREATE TABLE DigestJob (
    Id                TEXT    PRIMARY KEY,
    CreatedAtUtc      TEXT    NOT NULL,
    State             TEXT    NOT NULL,
    RepositoryIdsJson TEXT    NOT NULL,
    PreviewJson       TEXT,
    StepsJson         TEXT    NOT NULL,
    StartedAtUtc      TEXT,
    FinishedAtUtc     TEXT,
    DigestId          INTEGER,
    Error             TEXT,
    CHECK (PreviewJson IS NULL OR State IN ('Queued', 'Running'))
);

CREATE INDEX IX_DigestJob_Finished ON DigestJob (FinishedAtUtc);
