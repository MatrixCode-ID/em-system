/* Add alternate signer sets to System approvals: the request's set name and the per-set signer settings.
   Existing requests keep NULL in cApprovalRequestSet (the main set). Safe to run again. */
DROP PROCEDURE IF EXISTS mysql_upgrade_approval_alternate_set;
DELIMITER $$
CREATE PROCEDURE mysql_upgrade_approval_alternate_set()
BEGIN
 IF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ta_ApprovalSignerSetting') THEN
  SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Install approval v2 tables first';
 END IF;
 IF NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ta_ApprovalRequest' AND COLUMN_NAME='cApprovalRequestSet') THEN
  ALTER TABLE ta_ApprovalRequest ADD cApprovalRequestSet varchar(50) NULL AFTER cSubSummary;
 END IF;
END$$
DELIMITER ;
CALL mysql_upgrade_approval_alternate_set();
DROP PROCEDURE mysql_upgrade_approval_alternate_set;

CREATE TABLE IF NOT EXISTS `ta_ApprovalSignerSettingAlt` (
   `cApprovalSignerSettingAltId` char(26) NOT NULL,
   `cApprovalSignerSettingId` char(26) NOT NULL,
   `cApprovalSignerSettingAltSet` varchar(50) NOT NULL,
   `cApprovalSignerSettingAltDynamic` bit NOT NULL,
   `cApprovalSignerSettingAltSkip` bit NOT NULL,
   `cUserId` char(26) NULL,
   `ustamp` datetime(6) NOT NULL,
   `datestamp` datetime(6) NOT NULL,
   `json_object` longtext NULL,
   CONSTRAINT `PK_ta_ApprovalSignerSettingAlt` PRIMARY KEY (`cApprovalSignerSettingAltId`),
   CONSTRAINT `FK_ApprovalSignerSettingAlt_0` FOREIGN KEY (`cApprovalSignerSettingId`) REFERENCES `ta_ApprovalSignerSetting` (`cApprovalSignerSettingId`),
   CONSTRAINT `FK_ApprovalSignerSettingAlt_1` FOREIGN KEY (`cUserId`) REFERENCES `ta_User` (`cUserId`)
,
   UNIQUE KEY `UX_ApprovalSettingAlt` (`cApprovalSignerSettingId`, `cApprovalSignerSettingAltSet`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE TABLE IF NOT EXISTS `ta_ApprovalSignerSettingAltBackup` (
   `cApprovalSignerSettingAltBackupId` char(26) NOT NULL,
   `cApprovalSignerSettingAltId` char(26) NOT NULL,
   `cUserId` char(26) NOT NULL,
   `cApprovalSignerSettingAltBackupOrder` int NOT NULL,
   `ustamp` datetime(6) NOT NULL,
   `datestamp` datetime(6) NOT NULL,
   `json_object` longtext NULL,
   CONSTRAINT `PK_ta_ApprovalSignerSettingAltBackup` PRIMARY KEY (`cApprovalSignerSettingAltBackupId`),
   CONSTRAINT `FK_ApprovalSignerSettingAltBackup_0` FOREIGN KEY (`cApprovalSignerSettingAltId`) REFERENCES `ta_ApprovalSignerSettingAlt` (`cApprovalSignerSettingAltId`),
   CONSTRAINT `FK_ApprovalSignerSettingAltBackup_1` FOREIGN KEY (`cUserId`) REFERENCES `ta_User` (`cUserId`)
,
   UNIQUE KEY `UX_ApprovalSettingAltBackup` (`cApprovalSignerSettingAltId`, `cUserId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;

CREATE OR REPLACE VIEW vi_ApprovalRequestStatus AS
SELECT r.cApprovalRequestId, r.cApprovalRequestKind, r.cApprovalName, r.cSubjectKey,
       r.cSummary, r.cSubSummary, r.cApprovalRequestSet, r.cApprovalRequestStage, r.cApprovalRequestLevel,
       r.cApprovalRequestCompletedDate,
       (SELECT GROUP_CONCAT(s.cApprovalRequestStepName SEPARATOR ', ')
        FROM ta_ApprovalRequestStep s
        WHERE s.cApprovalRequestId=r.cApprovalRequestId
          AND s.cApprovalRequestStepLevel=r.cApprovalRequestLevel
          AND s.cApprovalRequestStepStage=0 AND r.cApprovalRequestStage=1) AS cvApprovalActiveStep
FROM ta_ApprovalRequest r;
