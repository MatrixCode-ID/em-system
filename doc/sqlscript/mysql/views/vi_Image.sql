-- MySQL 8.0+. Requires tables/130-image.sql.
CREATE OR REPLACE VIEW vi_Image AS
SELECT i.*, f.cImageFolderName AS cvImageFolderName, p.cImageProfileName AS cvImageProfileName,
       (SELECT COUNT(*) FROM ta_ImageVariant v WHERE v.cImageId = i.cImageId) AS ccImageVariantCount,
       (SELECT COUNT(*) FROM ta_ImageVariant v WHERE v.cImageId = i.cImageId AND v.cImageVariantState = 3) AS ccImageVariantProblemCount,
       (SELECT COUNT(*) FROM ta_ImageVariant v WHERE v.cImageId = i.cImageId AND v.cImageVariantState IN (0, 1, 4)) AS ccImageVariantWaitingCount,
       (SELECT COUNT(*) FROM ta_ImageLink l WHERE l.cImageId = i.cImageId) AS ccImageLinkCount
FROM ta_Image i
LEFT JOIN ta_ImageFolder f ON f.cImageFolderId = i.cImageFolderId
LEFT JOIN ta_ImageProfile p ON p.cImageProfileId = i.cImageProfileId;
