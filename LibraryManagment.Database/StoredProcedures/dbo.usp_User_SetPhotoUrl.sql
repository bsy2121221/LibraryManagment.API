-- Sets (or clears) a user's profile photo URL. Returns the previous URL so the API can delete the old file.
-- Errors: 50404 not found
CREATE PROCEDURE dbo.usp_User_SetPhotoUrl
    @Id       INT,
    @PhotoUrl NVARCHAR(500) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();
    DECLARE @PreviousUrl NVARCHAR(500);

    SELECT @PreviousUrl = PhotoUrl
    FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id;

    IF @@ROWCOUNT = 0
        THROW 50404, N'User not found.', 1;

    UPDATE dbo.Users
    SET PhotoUrl = @PhotoUrl,
        UpdatedAt = @Now
    WHERE Id = @Id;

    SELECT @PreviousUrl AS PreviousPhotoUrl;
END
