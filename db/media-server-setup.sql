-- Media server (FTP) used by the backoffice and the kiosk, plus an example of home videos.
-- Run on the shop's database AFTER create-or-update-database.sql.
-- Fill in the user name and password here, in SSMS: never commit this file with real credentials.

MERGE [MediaServer] AS t
USING (SELECT 1 AS [Id]) AS s ON t.[Id] = s.[Id]
WHEN MATCHED THEN UPDATE SET
    [IsEnabled] = 1, [Host] = N'ftp.vs2app.com', [Port] = 9933,
    [UserName] = N'<user>', [Password] = N'<password>',
    [UseTls] = 0,                       -- 1 = explicit FTPS, if the server supports it
    [ImageFolder] = N'/images', [VideoFolder] = N'/videos'
WHEN NOT MATCHED THEN INSERT ([Id], [IsEnabled], [Host], [Port], [UserName], [Password], [UseTls], [ImageFolder], [VideoFolder])
    VALUES (1, 1, N'ftp.vs2app.com', 9933, N'<user>', N'<password>', 0, N'/images', N'/videos');

-- Home videos (file names relative to VideoFolder on the server and media/videos on the kiosk).
-- ShowFrom / ShowUntil = yearly period as MMdd (NULL / NULL = all year; 1215 → 106 crosses the new year).
-- IsEnabled = 0 turns a video off without deleting it.
-- SortOrder = play order (smallest first). Ids are generated: do not give one.
-- INSERT INTO [HomeVideos] ([FileName], [IsEnabled], [SortOrder], [ShowFrom], [ShowUntil]) VALUES
--     (N'presentation.mp4', 1, 1, NULL, NULL),
--     (N'noel.mp4',         1, 0, 1201, 1231);

-- Catalogue pictures: just put the file name in the image fields, e.g.
-- UPDATE [Products] SET [ImagePaths] = N'["coca-33cl.png"]' WHERE [Id] = 10;
-- UPDATE [Categories] SET [ImagePath] = N'boissons.png' WHERE [Id] = 1;
