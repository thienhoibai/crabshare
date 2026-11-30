-- QC has finished with no saleable stock. Orders and refunds still follow their normal lifecycle.
ALTER TABLE dbo.batch DROP CONSTRAINT ck_batch_status;
ALTER TABLE dbo.batch ADD CONSTRAINT ck_batch_status CHECK (status IN (
    'Draft', 'PendingApproval', 'NeedsRevision', 'Rejected', 'Funding', 'Cancelled',
    'Sourcing', 'Stocked', 'InProduction', 'Harvesting', 'Selling', 'ClosingNoStock',
    'Liquidating', 'AwaitingSettlement', 'Settling', 'Settlement', 'Closed'));
