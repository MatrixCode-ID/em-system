-- MySQL 8.0+. Requires tables/130-image.sql.
CREATE OR REPLACE VIEW vi_ImageVariant AS
SELECT v.*, i.cImageName AS cvImageName, i.cImageOwner AS cvImageOwner, i.cImageState AS cvImageState,
       (SELECT MAX(l.cImageLinkPath) FROM ta_ImageLink l WHERE l.cImageVariantId = v.cImageVariantId) AS cvImageLinkPath
FROM ta_ImageVariant v
JOIN ta_Image i ON i.cImageId = v.cImageId;
