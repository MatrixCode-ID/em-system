/* Image Storage, MySQL 8.0+: images, their variants, profiles, management folders, tags and public links.
   Requires tables/010-core.sql (ta_Meta holds the settings) and tables/060-objectstore.sql (the files live in a
   managed bucket of object storage). Run views/vi_Image.sql and views/vi_ImageVariant.sql afterwards.
   Re-runnable; creates missing objects only. No seed data. The application supplies ULIDs and stamps.

   State values (defined by the application):
     cImageState          0 Active, -1 Deleted (soft delete; purge removes the row and its files)
     cImageFormat         1 Jpeg, 2 Png, 3 WebP, 4 Tiff, 5 Bmp, 6 Gif, 7 Heic, 8 Psd, 9 Svg
     cImageVariantSource  0 Manual, 1 Profile
     cImageVariantState   0 Pending, 1 Processing, 2 Ready, 3 Failed, 4 Outdated (waiting to be made again)
     cImageProfileState   0 Active, -1 Inactive
     cImageLinkState      0 Active

   Files are kept in object storage under <cImageId>/original, <cImageId>/v/<cImageVariantId> and <cImageId>/thumb.
   A folder (ta_ImageFolder) only arranges images in the manager. A public link (ta_ImageLink) names one file: the
   original when cImageVariantId is NULL, otherwise that variant. Public folders are derived from cImageLinkFolder.
   Link folders, file names and variant names are lowercase ASCII; tag names are stored in lowercase. */
CREATE TABLE IF NOT EXISTS ta_ImageProfile (
 cImageProfileId char(26) NOT NULL, cImageProfileName varchar(100) NOT NULL, cImageProfileState int NOT NULL DEFAULT 0,
 cImageProfileNote varchar(500) NULL, cImageProfileDeclared tinyint(1) NOT NULL DEFAULT 0,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageProfileId), UNIQUE KEY UQ_ta_ImageProfile_cImageProfileName(cImageProfileName)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageProfileVariant (
 cImageProfileVariantId char(26) NOT NULL, cImageProfileId char(26) NOT NULL, cImageProfileVariantName varchar(50) NOT NULL,
 cImageProfileVariantOrder int NOT NULL DEFAULT -1, cImageProfileVariantSpec longtext NOT NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageProfileVariantId),
 UNIQUE KEY UQ_ta_ImageProfileVariant_Profile_Name(cImageProfileId,cImageProfileVariantName),
 CONSTRAINT FK_ta_ImageProfileVariant_ta_ImageProfile FOREIGN KEY(cImageProfileId) REFERENCES ta_ImageProfile(cImageProfileId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageFolder (
 cImageFolderId char(26) NOT NULL, cImageFolderOwner varchar(100) NOT NULL, cImageFolderParentId char(26) NULL,
 cImageFolderName varchar(100) NOT NULL, cImageFolderOrder int NOT NULL DEFAULT -1,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageFolderId), KEY IX_ta_ImageFolder_Owner_Parent(cImageFolderOwner,cImageFolderParentId,cImageFolderOrder),
 CONSTRAINT FK_ta_ImageFolder_ta_ImageFolder_Parent FOREIGN KEY(cImageFolderParentId) REFERENCES ta_ImageFolder(cImageFolderId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_Image (
 cImageId char(26) NOT NULL, cImageName varchar(255) NOT NULL, cImageState int NOT NULL DEFAULT 0, cImageOwner varchar(100) NOT NULL,
 cImageFolderId char(26) NULL, cImageProfileId char(26) NULL, cImageAlt varchar(500) NULL,
 cImageFocusX double NOT NULL DEFAULT 0.5, cImageFocusY double NOT NULL DEFAULT 0.5,
 cImageFileName varchar(255) NOT NULL, cImageMime varchar(100) NOT NULL, cImageFormat int NOT NULL,
 cImageWidth int NOT NULL, cImageHeight int NOT NULL, cImageBytes bigint NOT NULL, cImageVersion int NOT NULL DEFAULT 1,
 cImageWarning varchar(500) NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageId), KEY IX_ta_Image_Owner_Folder(cImageOwner,cImageFolderId,cImageState),
 KEY IX_ta_Image_cImageFolderId(cImageFolderId), KEY IX_ta_Image_cImageProfileId(cImageProfileId),
 CONSTRAINT FK_ta_Image_ta_ImageFolder FOREIGN KEY(cImageFolderId) REFERENCES ta_ImageFolder(cImageFolderId),
 CONSTRAINT FK_ta_Image_ta_ImageProfile FOREIGN KEY(cImageProfileId) REFERENCES ta_ImageProfile(cImageProfileId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageVariant (
 cImageVariantId char(26) NOT NULL, cImageId char(26) NOT NULL, cImageVariantName varchar(50) NOT NULL,
 cImageVariantState int NOT NULL DEFAULT 0, cImageVariantSource int NOT NULL DEFAULT 0, cImageVariantSpec longtext NOT NULL,
 cImageVariantError varchar(1000) NULL, cImageVariantAttempts int NOT NULL DEFAULT 0, cImageVariantMime varchar(100) NULL,
 cImageVariantWidth int NULL, cImageVariantHeight int NULL, cImageVariantBytes bigint NULL, cImageVariantVersion int NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageVariantId), UNIQUE KEY UQ_ta_ImageVariant_Image_Name(cImageId,cImageVariantName),
 KEY IX_ta_ImageVariant_State(cImageVariantState,ustamp),
 CONSTRAINT FK_ta_ImageVariant_ta_Image FOREIGN KEY(cImageId) REFERENCES ta_Image(cImageId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageTag (
 cImageTagId char(26) NOT NULL, cImageTagName varchar(100) NOT NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageTagId), UNIQUE KEY UQ_ta_ImageTag_cImageTagName(cImageTagName)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageTagLink (
 cImageId char(26) NOT NULL, cImageTagId char(26) NOT NULL, datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3),
 PRIMARY KEY(cImageId,cImageTagId), KEY IX_ta_ImageTagLink_cImageTagId(cImageTagId),
 CONSTRAINT FK_ta_ImageTagLink_ta_Image FOREIGN KEY(cImageId) REFERENCES ta_Image(cImageId),
 CONSTRAINT FK_ta_ImageTagLink_ta_ImageTag FOREIGN KEY(cImageTagId) REFERENCES ta_ImageTag(cImageTagId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
CREATE TABLE IF NOT EXISTS ta_ImageLink (
 cImageLinkId char(26) NOT NULL, cImageId char(26) NOT NULL, cImageVariantId char(26) NULL, cImageLinkState int NOT NULL DEFAULT 0,
 cImageLinkFolder varchar(400) NOT NULL, cImageLinkFileName varchar(100) NOT NULL, cImageLinkPath varchar(400) NOT NULL,
 ustamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), datestamp datetime(3) NOT NULL DEFAULT CURRENT_TIMESTAMP(3), json_object longtext NULL,
 PRIMARY KEY(cImageLinkId), UNIQUE KEY UQ_ta_ImageLink_cImageLinkPath(cImageLinkPath),
 KEY IX_ta_ImageLink_cImageLinkFolder(cImageLinkFolder,cImageLinkFileName), KEY IX_ta_ImageLink_Image_Variant(cImageId,cImageVariantId),
 CONSTRAINT FK_ta_ImageLink_ta_Image FOREIGN KEY(cImageId) REFERENCES ta_Image(cImageId),
 CONSTRAINT FK_ta_ImageLink_ta_ImageVariant FOREIGN KEY(cImageVariantId) REFERENCES ta_ImageVariant(cImageVariantId)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_0900_ai_ci;
