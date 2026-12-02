-- Adds the source of approval attachments linked from object storage (bucket name and object id). Existing rows keep
-- NULL in both columns, which marks a file uploaded to the engine's own attachment bucket; safe to run again. Run
-- before starting an API that has these columns in its model.
SET XACT_ABORT ON;
IF OBJECT_ID(N'dbo.ta_ApprovalRequestAttachment', N'U') IS NULL
   THROW 51000, 'Install approval v2 before applying the attachment link update.', 1;

IF COL_LENGTH(N'dbo.ta_ApprovalRequestAttachment', N'cApprovalRequestAttachmentBucket') IS NULL
   ALTER TABLE [dbo].[ta_ApprovalRequestAttachment] ADD [cApprovalRequestAttachmentBucket] varchar(63) NULL;
IF COL_LENGTH(N'dbo.ta_ApprovalRequestAttachment', N'cStoreObjectId') IS NULL
   ALTER TABLE [dbo].[ta_ApprovalRequestAttachment] ADD [cStoreObjectId] char(26) NULL;
GO
