/*
    130 - Image Storage: images, their variants, profiles, management folders, tags and public links.

    Run on the core database after tables/010-core.sql (ta_Meta holds the settings) and
    tables/060-objectstore.sql (the files live in a managed bucket of object storage). Then run
    views/vi_Image.sql and views/vi_ImageVariant.sql after all tables/ files.
    Safe to run again: every object is created only when it is missing. No seed data.
    The application supplies ULIDs and stamps. Guide: doc/engine/engine-image-storage.md.

    State values (defined by the application):
      cImageState                0 Active, -1 Deleted (soft delete; purge removes the row and its files)
      cImageFormat               1 Jpeg, 2 Png, 3 WebP, 4 Tiff, 5 Bmp, 6 Gif, 7 Heic, 8 Psd, 9 Svg
      cImageVariantSource        0 Manual, 1 Profile
      cImageVariantState         0 Pending, 1 Processing, 2 Ready, 3 Failed, 4 Outdated (waiting to be made again)
      cImageProfileState         0 Active, -1 Inactive
      cImageLinkState            0 Active

    Files are kept in object storage under <cImageId>/original, <cImageId>/v/<cImageVariantId> and
    <cImageId>/thumb. cImageVersion and cImageVariantVersion are the object versions of those files.

    A folder (ta_ImageFolder) only arranges images in the manager; it is neither part of the storage key
    nor of a public link. A public link (ta_ImageLink) names one file: the original when cImageVariantId is
    NULL, otherwise that variant. Public folders are derived from cImageLinkFolder and are not stored as rows.
    Link folders, file names and variant names are lowercase ASCII, so they compare the same under any collation.
    Tag names are stored in lowercase.
*/

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF OBJECT_ID(N'[dbo].[ta_Meta]', N'U') IS NULL
   THROW 51000, 'Install tables/010-core.sql before this script.', 1;
GO

IF OBJECT_ID(N'[dbo].[ta_ImageProfile]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageProfile] (
   [cImageProfileId]        char(26)       NOT NULL,
   [cImageProfileName]      varchar(100)   NOT NULL,   -- unique
   [cImageProfileState]     int            NOT NULL CONSTRAINT [DF_ta_ImageProfile_cImageProfileState] DEFAULT (0),
   [cImageProfileNote]      nvarchar(500)  NULL,
   [cImageProfileDeclared]  bit            NOT NULL CONSTRAINT [DF_ta_ImageProfile_cImageProfileDeclared] DEFAULT (0),   -- first created from an application declaration
   [ustamp]                 datetime       NOT NULL CONSTRAINT [DF_ta_ImageProfile_ustamp] DEFAULT (getutcdate()),
   [datestamp]              datetime       NOT NULL CONSTRAINT [DF_ta_ImageProfile_datestamp] DEFAULT (getutcdate()),
   [json_object]            nvarchar(max)  NULL,
   CONSTRAINT [PK_ta_ImageProfile] PRIMARY KEY CLUSTERED ([cImageProfileId]),
   CONSTRAINT [UQ_ta_ImageProfile_cImageProfileName] UNIQUE ([cImageProfileName])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageProfileVariant]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageProfileVariant] (
   [cImageProfileVariantId]     char(26)       NOT NULL,
   [cImageProfileId]            char(26)       NOT NULL,
   [cImageProfileVariantName]   varchar(50)    NOT NULL,   -- unique per profile
   [cImageProfileVariantOrder]  int            NOT NULL CONSTRAINT [DF_ta_ImageProfileVariant_cImageProfileVariantOrder] DEFAULT (-1),
   [cImageProfileVariantSpec]   nvarchar(max)  NOT NULL,   -- JSON of the variant specification
   [ustamp]                     datetime       NOT NULL CONSTRAINT [DF_ta_ImageProfileVariant_ustamp] DEFAULT (getutcdate()),
   [datestamp]                  datetime       NOT NULL CONSTRAINT [DF_ta_ImageProfileVariant_datestamp] DEFAULT (getutcdate()),
   [json_object]                nvarchar(max)  NULL,
   CONSTRAINT [PK_ta_ImageProfileVariant] PRIMARY KEY CLUSTERED ([cImageProfileVariantId]),
   CONSTRAINT [UQ_ta_ImageProfileVariant_Profile_Name] UNIQUE ([cImageProfileId], [cImageProfileVariantName]),
   CONSTRAINT [FK_ta_ImageProfileVariant_ta_ImageProfile] FOREIGN KEY ([cImageProfileId]) REFERENCES [dbo].[ta_ImageProfile] ([cImageProfileId])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageFolder]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageFolder] (
   [cImageFolderId]        char(26)       NOT NULL,
   [cImageFolderOwner]     nvarchar(100)  NOT NULL,   -- the application (collection) the folder belongs to
   [cImageFolderParentId]  char(26)       NULL,       -- NULL for a folder directly under its application
   [cImageFolderName]      nvarchar(100)  NOT NULL,   -- unique per application and parent (enforced by the application)
   [cImageFolderOrder]     int            NOT NULL CONSTRAINT [DF_ta_ImageFolder_cImageFolderOrder] DEFAULT (-1),
   [ustamp]                datetime       NOT NULL CONSTRAINT [DF_ta_ImageFolder_ustamp] DEFAULT (getutcdate()),
   [datestamp]             datetime       NOT NULL CONSTRAINT [DF_ta_ImageFolder_datestamp] DEFAULT (getutcdate()),
   [json_object]           nvarchar(max)  NULL,
   CONSTRAINT [PK_ta_ImageFolder] PRIMARY KEY CLUSTERED ([cImageFolderId]),
   CONSTRAINT [FK_ta_ImageFolder_ta_ImageFolder_Parent] FOREIGN KEY ([cImageFolderParentId]) REFERENCES [dbo].[ta_ImageFolder] ([cImageFolderId])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_Image]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_Image] (
   [cImageId]         char(26)       NOT NULL,
   [cImageName]       nvarchar(255)  NOT NULL,   -- display name
   [cImageState]      int            NOT NULL CONSTRAINT [DF_ta_Image_cImageState] DEFAULT (0),
   [cImageOwner]      nvarchar(100)  NOT NULL,   -- the application (collection) that manages the image; free text
   [cImageFolderId]   char(26)       NULL,
   [cImageProfileId]  char(26)       NULL,
   [cImageAlt]        nvarchar(500)  NULL,       -- alternative text / caption
   [cImageFocusX]     float          NOT NULL CONSTRAINT [DF_ta_Image_cImageFocusX] DEFAULT (0.5),   -- focus point, 0 (left) to 1 (right)
   [cImageFocusY]     float          NOT NULL CONSTRAINT [DF_ta_Image_cImageFocusY] DEFAULT (0.5),   -- focus point, 0 (top) to 1 (bottom)
   [cImageFileName]   nvarchar(255)  NOT NULL,   -- file name of the uploaded original
   [cImageMime]       varchar(100)   NOT NULL,
   [cImageFormat]     int            NOT NULL,
   [cImageWidth]      int            NOT NULL,
   [cImageHeight]     int            NOT NULL,
   [cImageBytes]      bigint         NOT NULL,
   [cImageVersion]    int            NOT NULL CONSTRAINT [DF_ta_Image_cImageVersion] DEFAULT (1),   -- object version of the original
   [cImageWarning]    nvarchar(500)  NULL,       -- e.g. an SVG with active content
   [ustamp]           datetime       NOT NULL CONSTRAINT [DF_ta_Image_ustamp] DEFAULT (getutcdate()),
   [datestamp]        datetime       NOT NULL CONSTRAINT [DF_ta_Image_datestamp] DEFAULT (getutcdate()),
   [json_object]      nvarchar(max)  NULL,
   CONSTRAINT [PK_ta_Image] PRIMARY KEY CLUSTERED ([cImageId]),
   CONSTRAINT [FK_ta_Image_ta_ImageFolder] FOREIGN KEY ([cImageFolderId]) REFERENCES [dbo].[ta_ImageFolder] ([cImageFolderId]),
   CONSTRAINT [FK_ta_Image_ta_ImageProfile] FOREIGN KEY ([cImageProfileId]) REFERENCES [dbo].[ta_ImageProfile] ([cImageProfileId])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageVariant]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageVariant] (
   [cImageVariantId]        char(26)        NOT NULL,
   [cImageId]               char(26)        NOT NULL,
   [cImageVariantName]      varchar(50)     NOT NULL,   -- unique per image; lowercase letters, digits and '-'
   [cImageVariantState]     int             NOT NULL CONSTRAINT [DF_ta_ImageVariant_cImageVariantState] DEFAULT (0),
   [cImageVariantSource]    int             NOT NULL CONSTRAINT [DF_ta_ImageVariant_cImageVariantSource] DEFAULT (0),
   [cImageVariantSpec]      nvarchar(max)   NOT NULL,   -- JSON of the variant specification
   [cImageVariantError]     nvarchar(1000)  NULL,
   [cImageVariantAttempts]  int             NOT NULL CONSTRAINT [DF_ta_ImageVariant_cImageVariantAttempts] DEFAULT (0),
   [cImageVariantMime]      varchar(100)    NULL,       -- result of the last successful run
   [cImageVariantWidth]     int             NULL,
   [cImageVariantHeight]    int             NULL,
   [cImageVariantBytes]     bigint          NULL,
   [cImageVariantVersion]   int             NULL,       -- object version of the result; NULL until the first run succeeds
   [ustamp]                 datetime        NOT NULL CONSTRAINT [DF_ta_ImageVariant_ustamp] DEFAULT (getutcdate()),
   [datestamp]              datetime        NOT NULL CONSTRAINT [DF_ta_ImageVariant_datestamp] DEFAULT (getutcdate()),
   [json_object]            nvarchar(max)   NULL,
   CONSTRAINT [PK_ta_ImageVariant] PRIMARY KEY CLUSTERED ([cImageVariantId]),
   CONSTRAINT [UQ_ta_ImageVariant_Image_Name] UNIQUE ([cImageId], [cImageVariantName]),
   CONSTRAINT [FK_ta_ImageVariant_ta_Image] FOREIGN KEY ([cImageId]) REFERENCES [dbo].[ta_Image] ([cImageId])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageTag]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageTag] (
   [cImageTagId]    char(26)       NOT NULL,
   [cImageTagName]  nvarchar(100)  NOT NULL,   -- unique, stored in lowercase
   [ustamp]         datetime       NOT NULL CONSTRAINT [DF_ta_ImageTag_ustamp] DEFAULT (getutcdate()),
   [datestamp]      datetime       NOT NULL CONSTRAINT [DF_ta_ImageTag_datestamp] DEFAULT (getutcdate()),
   [json_object]    nvarchar(max)  NULL,
   CONSTRAINT [PK_ta_ImageTag] PRIMARY KEY CLUSTERED ([cImageTagId]),
   CONSTRAINT [UQ_ta_ImageTag_cImageTagName] UNIQUE ([cImageTagName])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageTagLink]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageTagLink] (
   [cImageId]     char(26)  NOT NULL,
   [cImageTagId]  char(26)  NOT NULL,
   [datestamp]    datetime  NOT NULL CONSTRAINT [DF_ta_ImageTagLink_datestamp] DEFAULT (getutcdate()),
   CONSTRAINT [PK_ta_ImageTagLink] PRIMARY KEY CLUSTERED ([cImageId], [cImageTagId]),
   CONSTRAINT [FK_ta_ImageTagLink_ta_Image] FOREIGN KEY ([cImageId]) REFERENCES [dbo].[ta_Image] ([cImageId]),
   CONSTRAINT [FK_ta_ImageTagLink_ta_ImageTag] FOREIGN KEY ([cImageTagId]) REFERENCES [dbo].[ta_ImageTag] ([cImageTagId])
);
END
GO

IF OBJECT_ID(N'[dbo].[ta_ImageLink]', N'U') IS NULL
BEGIN
CREATE TABLE [dbo].[ta_ImageLink] (
   [cImageLinkId]        char(26)      NOT NULL,
   [cImageId]            char(26)      NOT NULL,
   [cImageVariantId]     char(26)      NULL,       -- NULL: the link serves the original
   [cImageLinkState]     int           NOT NULL CONSTRAINT [DF_ta_ImageLink_cImageLinkState] DEFAULT (0),
   [cImageLinkFolder]    varchar(400)  NOT NULL,   -- public folder without leading or trailing '/'; empty for the root
   [cImageLinkFileName]  varchar(100)  NOT NULL,   -- public file name with its extension
   [cImageLinkPath]      varchar(400)  NOT NULL,   -- folder + '/' + file name; unique
   [ustamp]              datetime      NOT NULL CONSTRAINT [DF_ta_ImageLink_ustamp] DEFAULT (getutcdate()),
   [datestamp]           datetime      NOT NULL CONSTRAINT [DF_ta_ImageLink_datestamp] DEFAULT (getutcdate()),
   [json_object]         nvarchar(max) NULL,
   CONSTRAINT [PK_ta_ImageLink] PRIMARY KEY CLUSTERED ([cImageLinkId]),
   CONSTRAINT [UQ_ta_ImageLink_cImageLinkPath] UNIQUE ([cImageLinkPath]),
   CONSTRAINT [FK_ta_ImageLink_ta_Image] FOREIGN KEY ([cImageId]) REFERENCES [dbo].[ta_Image] ([cImageId]),
   CONSTRAINT [FK_ta_ImageLink_ta_ImageVariant] FOREIGN KEY ([cImageVariantId]) REFERENCES [dbo].[ta_ImageVariant] ([cImageVariantId])
);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_ImageFolder_Owner_Parent' AND object_id = OBJECT_ID(N'[dbo].[ta_ImageFolder]'))
   CREATE INDEX [IX_ta_ImageFolder_Owner_Parent] ON [dbo].[ta_ImageFolder] ([cImageFolderOwner], [cImageFolderParentId], [cImageFolderOrder]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_Image_Owner_Folder' AND object_id = OBJECT_ID(N'[dbo].[ta_Image]'))
   CREATE INDEX [IX_ta_Image_Owner_Folder] ON [dbo].[ta_Image] ([cImageOwner], [cImageFolderId], [cImageState]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_Image_cImageFolderId' AND object_id = OBJECT_ID(N'[dbo].[ta_Image]'))
   CREATE INDEX [IX_ta_Image_cImageFolderId] ON [dbo].[ta_Image] ([cImageFolderId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_Image_cImageProfileId' AND object_id = OBJECT_ID(N'[dbo].[ta_Image]'))
   CREATE INDEX [IX_ta_Image_cImageProfileId] ON [dbo].[ta_Image] ([cImageProfileId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_ImageVariant_State' AND object_id = OBJECT_ID(N'[dbo].[ta_ImageVariant]'))
   CREATE INDEX [IX_ta_ImageVariant_State] ON [dbo].[ta_ImageVariant] ([cImageVariantState], [ustamp]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_ImageTagLink_cImageTagId' AND object_id = OBJECT_ID(N'[dbo].[ta_ImageTagLink]'))
   CREATE INDEX [IX_ta_ImageTagLink_cImageTagId] ON [dbo].[ta_ImageTagLink] ([cImageTagId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_ImageLink_cImageLinkFolder' AND object_id = OBJECT_ID(N'[dbo].[ta_ImageLink]'))
   CREATE INDEX [IX_ta_ImageLink_cImageLinkFolder] ON [dbo].[ta_ImageLink] ([cImageLinkFolder], [cImageLinkFileName]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ta_ImageLink_Image_Variant' AND object_id = OBJECT_ID(N'[dbo].[ta_ImageLink]'))
   CREATE INDEX [IX_ta_ImageLink_Image_Variant] ON [dbo].[ta_ImageLink] ([cImageId], [cImageVariantId]);
GO
