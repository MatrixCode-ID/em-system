-- Adds alternate signer sets to System approvals: the request's set name and the per-set signer settings
-- (primary signer, Dynamic Signer or Skip, plus four-eyes backups) that hang on each main step setting. Existing
-- requests keep NULL in cApprovalRequestSet, which means the main set. Tables and indexes that exist are left
-- untouched, so the script is safe to run again. Run before starting an API that has these columns in its model.
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO
IF OBJECT_ID(N'dbo.ta_ApprovalRequest', N'U') IS NULL OR OBJECT_ID(N'dbo.ta_ApprovalSignerSetting', N'U') IS NULL
   THROW 51000, 'Install approval v2 before applying the alternate signer set update.', 1;
GO
IF COL_LENGTH(N'dbo.ta_ApprovalRequest', N'cApprovalRequestSet') IS NULL
   ALTER TABLE [dbo].[ta_ApprovalRequest] ADD [cApprovalRequestSet] varchar(50) NULL;
GO

IF OBJECT_ID(N'dbo.ta_ApprovalSignerSettingAlt', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ApprovalSignerSettingAlt] (
   [cApprovalSignerSettingAltId] char(26) NOT NULL,
   [cApprovalSignerSettingId] char(26) NOT NULL,
   [cApprovalSignerSettingAltSet] varchar(50) NOT NULL,
   [cApprovalSignerSettingAltDynamic] bit NOT NULL,
   [cApprovalSignerSettingAltSkip] bit NOT NULL,
   [cUserId] char(26) NULL,
   [ustamp] datetime2 NOT NULL,
   [datestamp] datetime2 NOT NULL,
   [json_object] nvarchar(max) NULL,
   CONSTRAINT [PK_ta_ApprovalSignerSettingAlt] PRIMARY KEY ([cApprovalSignerSettingAltId]),
   CONSTRAINT [FK_ApprovalSignerSettingAlt_0] FOREIGN KEY ([cApprovalSignerSettingId]) REFERENCES [dbo].[ta_ApprovalSignerSetting] ([cApprovalSignerSettingId]),
   CONSTRAINT [FK_ApprovalSignerSettingAlt_1] FOREIGN KEY ([cUserId]) REFERENCES [dbo].[ta_User] ([cUserId])
);
END;
GO

IF OBJECT_ID(N'dbo.ta_ApprovalSignerSettingAltBackup', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ApprovalSignerSettingAltBackup] (
   [cApprovalSignerSettingAltBackupId] char(26) NOT NULL,
   [cApprovalSignerSettingAltId] char(26) NOT NULL,
   [cUserId] char(26) NOT NULL,
   [cApprovalSignerSettingAltBackupOrder] int NOT NULL,
   [ustamp] datetime2 NOT NULL,
   [datestamp] datetime2 NOT NULL,
   [json_object] nvarchar(max) NULL,
   CONSTRAINT [PK_ta_ApprovalSignerSettingAltBackup] PRIMARY KEY ([cApprovalSignerSettingAltBackupId]),
   CONSTRAINT [FK_ApprovalSignerSettingAltBackup_0] FOREIGN KEY ([cApprovalSignerSettingAltId]) REFERENCES [dbo].[ta_ApprovalSignerSettingAlt] ([cApprovalSignerSettingAltId]),
   CONSTRAINT [FK_ApprovalSignerSettingAltBackup_1] FOREIGN KEY ([cUserId]) REFERENCES [dbo].[ta_User] ([cUserId])
);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ApprovalSettingAlt' AND object_id = OBJECT_ID(N'dbo.ta_ApprovalSignerSettingAlt'))
CREATE UNIQUE INDEX [UX_ApprovalSettingAlt] ON [dbo].[ta_ApprovalSignerSettingAlt] ([cApprovalSignerSettingId], [cApprovalSignerSettingAltSet]) ;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UX_ApprovalSettingAltBackup' AND object_id = OBJECT_ID(N'dbo.ta_ApprovalSignerSettingAltBackup'))
CREATE UNIQUE INDEX [UX_ApprovalSettingAltBackup] ON [dbo].[ta_ApprovalSignerSettingAltBackup] ([cApprovalSignerSettingAltId], [cUserId]) ;
GO

-- Same definition as views/vi_ApprovalRequestStatus.sql; ALTER keeps existing permissions.
CREATE OR ALTER VIEW dbo.vi_ApprovalRequestStatus AS
SELECT r.cApprovalRequestId, r.cApprovalRequestKind, r.cApprovalName, r.cSubjectKey,
       r.cSummary, r.cSubSummary, r.cApprovalRequestSet, r.cApprovalRequestStage, r.cApprovalRequestLevel,
       r.cApprovalRequestCompletedDate,
       (SELECT STRING_AGG(s.cApprovalRequestStepName, N', ')
        FROM dbo.ta_ApprovalRequestStep s
        WHERE s.cApprovalRequestId=r.cApprovalRequestId
          AND s.cApprovalRequestStepLevel=r.cApprovalRequestLevel
          AND s.cApprovalRequestStepStage=0 AND r.cApprovalRequestStage=1) AS cvApprovalActiveStep
FROM dbo.ta_ApprovalRequest r;
GO
