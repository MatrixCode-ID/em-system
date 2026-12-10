/* Push notifications, MySQL 8.0+: devices registered per user, and the history of sent messages.
   Requires tables/010-core.sql (ta_User, ta_Meta). Run views/vi_PushDevice.sql afterwards.
   Re-runnable; creates missing objects only. No seed data. The application supplies ULIDs and stamps.
   Settings and the encrypted service account key live in ta_Meta. Guide: doc/engine/engine-push-notifications.md.

   ta_PushDevice: one row per application installation bound to one user.
     cPushDeviceAddressKind    1 Registration token, 2 Firebase installation id (reserved)
     cPushDeviceAddressHash    SHA-256 of the address, lowercase hex; unique (the address is too long to index)
     cPushDevicePlatform       android (other values reserved)
   ta_PushMessage: one row per message after it was processed (queued messages live in memory).
     cPushMessageTargetKind    1 Device, 2 User, 3 All devices
     cPushMessageState         1 Sent, 2 Partly sent, 3 Failed, 4 Skipped, 5 Sending (broadcast in progress)
   ta_PushMessageDevice: the result for each device of a message; removed together with the message.
     cPushMessageDeviceResult  1 Sent, 2 Token removed, 3 Failed */
CREATE TABLE IF NOT EXISTS ta_PushDevice (
 cPushDeviceId char(26) NOT NULL, cUserId char(26) NOT NULL, cPushDeviceInstallId char(26) NOT NULL,
 cPushDeviceAddressKind int NOT NULL DEFAULT 1, cPushDeviceAddress varchar(4096) NOT NULL, cPushDeviceAddressHash char(64) NOT NULL,
 cPushDevicePlatform varchar(20) NOT NULL, cPushDeviceAppId varchar(100) NOT NULL, cPushDeviceName varchar(255) NOT NULL,
 cPushDeviceLastSeen datetime(3) NOT NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
 PRIMARY KEY(cPushDeviceId),
 UNIQUE KEY UQ_ta_PushDevice_InstallId(cPushDeviceInstallId),
 UNIQUE KEY UQ_ta_PushDevice_AddressHash(cPushDeviceAddressHash),
 KEY IX_ta_PushDevice_cUserId(cUserId),
 KEY IX_ta_PushDevice_LastSeen(cPushDeviceLastSeen),
 CONSTRAINT CK_ta_PushDevice_AddressKind CHECK (cPushDeviceAddressKind IN (1, 2)),
 CONSTRAINT FK_ta_PushDevice_ta_User FOREIGN KEY(cUserId) REFERENCES ta_User(cUserId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_PushMessage (
 cPushMessageId char(26) NOT NULL, cPushMessageSource varchar(100) NOT NULL, cPushMessageTargetKind int NOT NULL,
 cPushMessageTarget varchar(255) NOT NULL, cUserId char(26) NULL, cPushMessageTitle varchar(255) NOT NULL,
 cPushMessageBody longtext NOT NULL, cPushMessageNavigation varchar(255) NULL, cPushMessageState int NOT NULL,
 cPushMessageDeviceCount int NOT NULL DEFAULT 0, cPushMessageSentCount int NOT NULL DEFAULT 0,
 cPushMessageRemovedCount int NOT NULL DEFAULT 0, cPushMessageFailedCount int NOT NULL DEFAULT 0,
 cPushMessageQueuedAt datetime(3) NOT NULL, cPushMessageFinishedAt datetime(3) NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
 PRIMARY KEY(cPushMessageId),
 KEY IX_ta_PushMessage_QueuedAt(cPushMessageQueuedAt),
 KEY IX_ta_PushMessage_cUserId(cUserId),
 CONSTRAINT CK_ta_PushMessage_TargetKind CHECK (cPushMessageTargetKind IN (1, 2, 3)),
 CONSTRAINT CK_ta_PushMessage_State CHECK (cPushMessageState BETWEEN 1 AND 5),
 CONSTRAINT FK_ta_PushMessage_ta_User FOREIGN KEY(cUserId) REFERENCES ta_User(cUserId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
-- cPushDeviceId has no foreign key: the device row may be removed while the history stays.
CREATE TABLE IF NOT EXISTS ta_PushMessageDevice (
 cPushMessageDeviceId char(26) NOT NULL, cPushMessageId char(26) NOT NULL, cPushDeviceId char(26) NULL,
 cPushMessageDeviceName varchar(255) NOT NULL, cPushMessageDeviceTokenTail char(8) NOT NULL,
 cPushMessageDeviceResult int NOT NULL, cPushMessageDeviceError varchar(100) NULL, cPushMessageDeviceAttempts int NOT NULL DEFAULT 1,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
 PRIMARY KEY(cPushMessageDeviceId),
 KEY IX_ta_PushMessageDevice_cPushMessageId(cPushMessageId),
 CONSTRAINT CK_ta_PushMessageDevice_Result CHECK (cPushMessageDeviceResult IN (1, 2, 3)),
 CONSTRAINT FK_ta_PushMessageDevice_ta_PushMessage FOREIGN KEY(cPushMessageId) REFERENCES ta_PushMessage(cPushMessageId) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
