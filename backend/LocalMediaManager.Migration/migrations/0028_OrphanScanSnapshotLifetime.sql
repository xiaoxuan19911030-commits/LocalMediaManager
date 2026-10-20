-- Scan results are durable orphan-resource evidence, not task-history children.
-- Deleting a completed scan task must not cascade-delete its latest snapshot.
DROP TRIGGER IF EXISTS OrphanResourceScan_KeepLatest;

CREATE TABLE OrphanResourceScanItems_New (
    ScanTaskId INTEGER NOT NULL,
    ResourceId INTEGER NOT NULL REFERENCES RetainedResources(Id) ON DELETE CASCADE,
    Classification TEXT NOT NULL,
    Reason TEXT NOT NULL,
    Size INTEGER NOT NULL,
    IdentityTicket TEXT,
    PRIMARY KEY(ScanTaskId,ResourceId)
);

INSERT INTO OrphanResourceScanItems_New(ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket)
SELECT ScanTaskId,ResourceId,Classification,Reason,Size,IdentityTicket FROM OrphanResourceScanItems;

DROP TABLE OrphanResourceScanItems;
ALTER TABLE OrphanResourceScanItems_New RENAME TO OrphanResourceScanItems;
CREATE INDEX IX_OrphanResourceScanItems_Page ON OrphanResourceScanItems(ScanTaskId,Classification,ResourceId);
