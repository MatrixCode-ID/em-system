/* Image variant read model: a variant with the name, application and state of its image and its public link path.
   Requires tables/130-image.sql. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
DROP VIEW IF EXISTS dbo.vi_ImageVariant;
GO
CREATE VIEW dbo.vi_ImageVariant AS
SELECT v.*, i.cImageName AS cvImageName, i.cImageOwner AS cvImageOwner, i.cImageState AS cvImageState,
       (SELECT MAX(l.cImageLinkPath) FROM dbo.ta_ImageLink l WHERE l.cImageVariantId = v.cImageVariantId) AS cvImageLinkPath
FROM dbo.ta_ImageVariant v
JOIN dbo.ta_Image i ON i.cImageId = v.cImageId;
GO
SELECT TOP 100 * FROM dbo.vi_ImageVariant;
GO
