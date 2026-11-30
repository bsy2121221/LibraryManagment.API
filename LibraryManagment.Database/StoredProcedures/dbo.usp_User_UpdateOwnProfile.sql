-- Student edits their own profile: name, email, address only.
-- Mobile and gender are admin-only (not changed here).
-- Errors: 50404 not found / inactive
CREATE PROCEDURE dbo.usp_User_UpdateOwnProfile
    @Id       INT,
    @FullName NVARCHAR(150),
    @Email    NVARCHAR(256),
    @Address  NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @Now DATETIME2(0) = SYSUTCDATETIME();
    DECLARE @CurrentIsActive BIT;
    DECLARE @CurFullName NVARCHAR(150), @CurEmail NVARCHAR(256), @CurAddress NVARCHAR(500);
    DECLARE @Changes NVARCHAR(400), @Data NVARCHAR(MAX);

    BEGIN TRANSACTION;

    SELECT @CurrentIsActive = IsActive,
           @CurFullName = FullName, @CurEmail = Email, @CurAddress = Address
    FROM dbo.Users WITH (UPDLOCK, HOLDLOCK)
    WHERE Id = @Id AND Role = 2;

    IF @CurrentIsActive IS NULL
        THROW 50404, N'Student not found.', 1;
    IF @CurrentIsActive = 0
        THROW 50400, N'This account is deactivated.', 1;

    UPDATE dbo.Users
    SET FullName = @FullName,
        Email = @Email,
        Address = @Address,
        UpdatedAt = @Now
    WHERE Id = @Id;

    SET @Changes = CONCAT_WS(N', ',
        IIF(@FullName COLLATE Latin1_General_CS_AS <> @CurFullName, N'name', NULL),
        IIF(ISNULL(@Email, N'') COLLATE Latin1_General_CS_AS <> ISNULL(@CurEmail, N''), N'email', NULL),
        IIF(ISNULL(@Address, N'') COLLATE Latin1_General_CS_AS <> ISNULL(@CurAddress, N''), N'address', NULL));

    IF @Changes <> N''
    BEGIN
        SET @Data = (SELECT @Changes AS Changes FOR JSON PATH, WITHOUT_ARRAY_WRAPPER);
        EXEC dbo.usp_Notification_EnqueueEvent @UserId = @Id, @EventType = 'ProfileUpdated', @DataJson = @Data;
    END

    COMMIT TRANSACTION;
END
