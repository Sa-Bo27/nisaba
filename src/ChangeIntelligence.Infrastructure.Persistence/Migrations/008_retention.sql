-- V1.0 : politique de rétention (D30). La purge des événements consulte les alertes qui les citent
-- (et la clé étrangère ON DELETE SET NULL aussi) : sans cet index, chaque suppression parcourrait Alert.
CREATE INDEX IX_Alert_Event ON Alert (EventId) WHERE EventId IS NOT NULL;
