/*
    140 - Push notifications: devices registered per user, and the history of sent messages.

    Run on the core database after tables/010-core.sql (ta_User, ta_Meta). Then run
    views/vi_PushDevice.sql after all tables/ files.
    Safe to run again: every object is created only when it is missing. No seed data.
    The application supplies ULIDs and stamps. Guide: doc/engine/engine-push-notifications.md.

    Settings and the encrypted service account key live in ta_Meta (Em.Push.Settings, Em.Push.Key,
    Em.Push.ServiceEnabled); they need no table here.

    ta_PushDevice: one row per application installation bound to one user.
      cPushDeviceAddressKind     1 Registration token, 2 Firebase installation id (reserved)
      cPushDeviceAddressHash     SHA-256 of the address, lowercase hex; unique, so one address belongs to one user
      cPushDevicePlatform        android (other values reserved)

    ta_PushMessage: one row per message after it was processed (not an outbox; queued messages live in memory).
      cPushMessageTargetKind     1 Device, 2 User, 3 All devices
      cPushMessageState          1 Sent, 2 Partly sent, 3 Failed, 4 Skipped, 5 Sending (broadcast in progress)
    ta_PushMessageDevice: the result for each device of a message; removed together with the message.
      cPushMessageDeviceResult   1 Sent, 2 Token removed, 3 Failed
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'[dbo].[ta_User]', N'U') IS NULL
   THROW 51000, 'Install tables/010-core.sql before this script.', 1;
GO

IF OBJECT_ID(N'[dbo].[ta_PushDevice]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_PushDevice] (
   [cPushDeviceId]          char(26)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cUserId]                char(26)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceInstallId]   char(26)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceAddressKind] int           NOT NULL CONSTRAINT [DF_ta_PushDevice_AddressKind] DEFAULT (1),
   [cPushDeviceAddress]     varchar(4096) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceAddressHash] char(64)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDevicePlatform]    varchar(20)   COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceAppId]       varchar(100)  COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceName]        varchar(255)  COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceLastSeen]    datetime      NOT NULL,
   [ustamp]                 datetime      NOT NULL,
   [datestamp]              datetime      NOT NULL,
   CONSTRAINT [PK_ta_PushDevice] PRIMARY KEY CLUSTERED ([cPushDeviceId]),
   CONSTRAINT [UQ_ta_PushDevice_InstallId] UNIQUE NONCLUSTERED ([cPushDeviceInstallId]),
   CONSTRAINT [UQ_ta_PushDevice_AddressHash] UNIQUE NONCLUSTERED ([cPushDeviceAddressHash]),
   CONSTRAINT [CK_ta_PushDevice_AddressKind] CHECK ([cPushDeviceAddressKind] IN (1, 2)),
   CONSTRAINT [FK_ta_PushDevice_ta_User] FOREIGN KEY ([cUserId]) REFERENCES [dbo].[ta_User] ([cUserId])
);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_PushDevice_cUserId' AND object_id = OBJECT_ID(N'[dbo].[ta_PushDevice]'))
   CREATE INDEX [IX_ta_PushDevice_cUserId] ON [dbo].[ta_PushDevice] ([cUserId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_PushDevice_LastSeen' AND object_id = OBJECT_ID(N'[dbo].[ta_PushDevice]'))
   CREATE INDEX [IX_ta_PushDevice_LastSeen] ON [dbo].[ta_PushDevice] ([cPushDeviceLastSeen]);
GO

IF OBJECT_ID(N'[dbo].[ta_PushMessage]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_PushMessage] (
   [cPushMessageId]           char(26)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageSource]       varchar(100)  COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageTargetKind]   int           NOT NULL,
   [cPushMessageTarget]       varchar(255)  COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cUserId]                  char(26)      COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
   [cPushMessageTitle]        nvarchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageBody]         nvarchar(max) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageNavigation]   varchar(255)  COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
   [cPushMessageState]        int           NOT NULL,
   [cPushMessageDeviceCount]  int           NOT NULL CONSTRAINT [DF_ta_PushMessage_DeviceCount] DEFAULT (0),
   [cPushMessageSentCount]    int           NOT NULL CONSTRAINT [DF_ta_PushMessage_SentCount] DEFAULT (0),
   [cPushMessageRemovedCount] int           NOT NULL CONSTRAINT [DF_ta_PushMessage_RemovedCount] DEFAULT (0),
   [cPushMessageFailedCount]  int           NOT NULL CONSTRAINT [DF_ta_PushMessage_FailedCount] DEFAULT (0),
   [cPushMessageQueuedAt]     datetime      NOT NULL,
   [cPushMessageFinishedAt]   datetime      NULL,
   [ustamp]                   datetime      NOT NULL,
   [datestamp]                datetime      NOT NULL,
   CONSTRAINT [PK_ta_PushMessage] PRIMARY KEY CLUSTERED ([cPushMessageId]),
   CONSTRAINT [CK_ta_PushMessage_TargetKind] CHECK ([cPushMessageTargetKind] IN (1, 2, 3)),
   CONSTRAINT [CK_ta_PushMessage_State] CHECK ([cPushMessageState] BETWEEN 1 AND 5),
   CONSTRAINT [FK_ta_PushMessage_ta_User] FOREIGN KEY ([cUserId]) REFERENCES [dbo].[ta_User] ([cUserId])
);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_PushMessage_QueuedAt' AND object_id = OBJECT_ID(N'[dbo].[ta_PushMessage]'))
   CREATE INDEX [IX_ta_PushMessage_QueuedAt] ON [dbo].[ta_PushMessage] ([cPushMessageQueuedAt]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_PushMessage_cUserId' AND object_id = OBJECT_ID(N'[dbo].[ta_PushMessage]'))
   CREATE INDEX [IX_ta_PushMessage_cUserId] ON [dbo].[ta_PushMessage] ([cUserId]);
GO

IF OBJECT_ID(N'[dbo].[ta_PushMessageDevice]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_PushMessageDevice] (
   [cPushMessageDeviceId]        char(26)     COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageId]              char(26)     COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushDeviceId]               char(26)     COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
   [cPushMessageDeviceName]      varchar(255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageDeviceTokenTail] char(8)      COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL,
   [cPushMessageDeviceResult]    int          NOT NULL,
   [cPushMessageDeviceError]     varchar(100) COLLATE SQL_Latin1_General_CP1_CI_AS NULL,
   [cPushMessageDeviceAttempts]  int          NOT NULL CONSTRAINT [DF_ta_PushMessageDevice_Attempts] DEFAULT (1),
   [ustamp]                      datetime     NOT NULL,
   [datestamp]                   datetime     NOT NULL,
   CONSTRAINT [PK_ta_PushMessageDevice] PRIMARY KEY CLUSTERED ([cPushMessageDeviceId]),
   CONSTRAINT [CK_ta_PushMessageDevice_Result] CHECK ([cPushMessageDeviceResult] IN (1, 2, 3)),
   -- cPushDeviceId has no foreign key: the device row may be removed while the history stays.
   CONSTRAINT [FK_ta_PushMessageDevice_ta_PushMessage] FOREIGN KEY ([cPushMessageId])
      REFERENCES [dbo].[ta_PushMessage] ([cPushMessageId]) ON DELETE CASCADE
);
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_PushMessageDevice_cPushMessageId' AND object_id = OBJECT_ID(N'[dbo].[ta_PushMessageDevice]'))
   CREATE INDEX [IX_ta_PushMessageDevice_cPushMessageId] ON [dbo].[ta_PushMessageDevice] ([cPushMessageId]);
GO
