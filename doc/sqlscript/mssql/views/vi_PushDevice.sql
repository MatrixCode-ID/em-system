/*
    vi_PushDevice - view, one object per file.

    Push devices for the manager without the full address: only the last 8 characters
    (cvPushDeviceAddressTail), plus the account and name of the owning user.
    Run after tables/140-push.sql and tables/010-core.sql. Safe to run again (DROP IF EXISTS, then CREATE).
    The query below the last GO is an execution test and may run along.
*/

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

DROP VIEW IF EXISTS [dbo].[vi_PushDevice];
GO

CREATE VIEW [dbo].[vi_PushDevice] AS
SELECT d.[cPushDeviceId], d.[cUserId], d.[cPushDeviceInstallId], d.[cPushDeviceAddressKind],
       d.[cPushDeviceAddressHash], d.[cPushDevicePlatform], d.[cPushDeviceAppId], d.[cPushDeviceName],
       d.[cPushDeviceLastSeen], d.[ustamp], d.[datestamp],
       CAST(RIGHT(d.[cPushDeviceAddress], 8) AS varchar(8)) AS [cvPushDeviceAddressTail],
       u.[cUserAccount] AS [cvUserAccount],
       c.[cContactFullName] AS [cvUserName]
FROM [dbo].[ta_PushDevice] d
JOIN [dbo].[ta_User] u ON u.[cUserId] = d.[cUserId]
LEFT JOIN [dbo].[ta_Contact] c ON c.[cContactId] = u.[cContactId];
GO

SELECT TOP 100 * FROM [dbo].[vi_PushDevice] ORDER BY [cPushDeviceLastSeen] DESC;
GO
