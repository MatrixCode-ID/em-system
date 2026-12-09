/* Image read model: an image with its folder and profile names and counters of its variants and public links.
   Requires tables/130-image.sql. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DROP VIEW IF EXISTS dbo.vi_Image;
GO
CREATE VIEW dbo.vi_Image AS
SELECT i.*, f.cImageFolderName AS cvImageFolderName, p.cImageProfileName AS cvImageProfileName,
       (SELECT COUNT(*) FROM dbo.ta_ImageVariant v WHERE v.cImageId = i.cImageId) AS ccImageVariantCount,
       (SELECT COUNT(*) FROM dbo.ta_ImageVariant v WHERE v.cImageId = i.cImageId AND v.cImageVariantState = 3) AS ccImageVariantProblemCount,
       (SELECT COUNT(*) FROM dbo.ta_ImageVariant v WHERE v.cImageId = i.cImageId AND v.cImageVariantState IN (0, 1, 4)) AS ccImageVariantWaitingCount,
       (SELECT COUNT(*) FROM dbo.ta_ImageLink l WHERE l.cImageId = i.cImageId) AS ccImageLinkCount
FROM dbo.ta_Image i
LEFT JOIN dbo.ta_ImageFolder f ON f.cImageFolderId = i.cImageFolderId
LEFT JOIN dbo.ta_ImageProfile p ON p.cImageProfileId = i.cImageProfileId;
GO
SELECT TOP 100 * FROM dbo.vi_Image;
GO
