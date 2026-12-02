/* Add the source of approval attachments linked from object storage; existing rows retain NULL (uploaded files). */
DROP PROCEDURE IF EXISTS mysql_upgrade_approval_attachment_link;
DELIMITER $$
CREATE PROCEDURE mysql_upgrade_approval_attachment_link()
BEGIN
 IF NOT EXISTS (SELECT 1 FROM information_schema.TABLES WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ta_ApprovalRequestAttachment') THEN
  SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT='Install approval v2 tables first';
 END IF;
 IF NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ta_ApprovalRequestAttachment' AND COLUMN_NAME='cApprovalRequestAttachmentBucket') THEN
  ALTER TABLE ta_ApprovalRequestAttachment ADD cApprovalRequestAttachmentBucket varchar(63) NULL AFTER cApprovalRequestCommentId;
 END IF;
 IF NOT EXISTS (SELECT 1 FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='ta_ApprovalRequestAttachment' AND COLUMN_NAME='cStoreObjectId') THEN
  ALTER TABLE ta_ApprovalRequestAttachment ADD cStoreObjectId char(26) NULL AFTER cApprovalRequestAttachmentBucket;
 END IF;
END$$
DELIMITER ;
CALL mysql_upgrade_approval_attachment_link();
DROP PROCEDURE mysql_upgrade_approval_attachment_link;
