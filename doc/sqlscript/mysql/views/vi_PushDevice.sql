-- MySQL 8.0+. Requires tables/140-push.sql and tables/010-core.sql.
-- Push devices for the manager without the full address: only the last 8 characters, plus the owner's account and name.
CREATE OR REPLACE VIEW vi_PushDevice AS
SELECT d.cPushDeviceId, d.cUserId, d.cPushDeviceInstallId, d.cPushDeviceAddressKind,
       d.cPushDeviceAddressHash, d.cPushDevicePlatform, d.cPushDeviceAppId, d.cPushDeviceName,
       d.cPushDeviceLastSeen, d.ustamp, d.datestamp,
       RIGHT(d.cPushDeviceAddress, 8) AS cvPushDeviceAddressTail,
       u.cUserAccount AS cvUserAccount,
       c.cContactFullName AS cvUserName
FROM ta_PushDevice d
JOIN ta_User u ON u.cUserId = d.cUserId
LEFT JOIN ta_Contact c ON c.cContactId = u.cContactId;
