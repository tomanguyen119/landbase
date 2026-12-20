-- =============================================================================
-- LANDBASE – SQL Server 2014 compatibility objects (ADR-106, docs/operations/SQL2014.md)
-- Run by LandBase.Migrator in legacy mode only, before the migrations, every time (idempotent). Never run on SQL Server 2016+ in modern mode.
-- Not a numbered migration on purpose: a database migrated in modern mode must stay exactly as before.
--   * session context: sec.SessionContext / sec.SessionValue + sec.usp_set_session_context (same parameters as sys.sp_set_session_context)
--     and sec.fn_session_context (stand-in for SESSION_CONTEXT);
--   * row-level security catalogue written by the rewritten V004 (sec.LegacyRls*), used to build the filtering views;
--   * JSON stand-ins: dbo.LandBaseIsJson (CHECK constraints), dbo.LandBaseOpenJson / LandBaseJsonValue / LandBaseJsonQuery.
-- Tables are created once and never altered here (the predicate functions are schema-bound to sec.SessionContext); a change needs a new,
-- explicit step in LegacyMigrationRewriter.Prelude.
-- =============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF SCHEMA_ID(N'sec') IS NULL EXEC(N'CREATE SCHEMA [sec]');
GO
-- One row per server session (SPID). A row is valid only while CONTEXT_INFO() of the session equals its random Nonce, and it can be (re)started only
-- once per login_time of the session (sys.dm_exec_sessions: renewed when a pooled connection is reset): see sec.usp_set_session_context.
IF OBJECT_ID(N'sec.SessionContext', N'U') IS NULL
CREATE TABLE sec.SessionContext (
    Spid               smallint        NOT NULL CONSTRAINT PK_sec_SessionContext PRIMARY KEY,
    Nonce              varbinary(128)  NOT NULL,
    LoginTime          datetime        NOT NULL,
    ContextTenantId    bigint          NULL,     -- typed copies of the keys the row-level security predicates read
    LegalEntityList    nvarchar(4000)  NULL,     -- ",1,2,3," (sorted, distinct) from LegalEntityIds
    IsSystem           bit             NULL,
    StartedAt          datetime2(3)    NOT NULL CONSTRAINT DF_sec_SessionContext_StartedAt DEFAULT SYSUTCDATETIME()
);
GO
IF OBJECT_ID(N'sec.SessionValue', N'U') IS NULL
CREATE TABLE sec.SessionValue (
    Spid        smallint      NOT NULL,
    Name        sysname       NOT NULL,
    Value       sql_variant   NULL,
    IsReadOnly  bit           NOT NULL,
    CONSTRAINT PK_sec_SessionValue PRIMARY KEY (Spid, Name)
);
GO
-- Security policies of the migrations (CREATE / ALTER SECURITY POLICY rewritten into rows) and the state of the filtering views.
IF OBJECT_ID(N'sec.LegacyRlsPolicy', N'U') IS NULL
CREATE TABLE sec.LegacyRlsPolicy (
    PolicyName  sysname  NOT NULL CONSTRAINT PK_sec_LegacyRlsPolicy PRIMARY KEY,
    IsEnabled   bit      NOT NULL
);
GO
IF OBJECT_ID(N'sec.LegacyRlsPredicate', N'U') IS NULL
CREATE TABLE sec.LegacyRlsPredicate (
    PolicyName     sysname        NOT NULL,
    TableSchema    sysname        NOT NULL,
    TableName      sysname        NOT NULL,
    PredicateType  nvarchar(30)   NOT NULL,  -- FILTER | BLOCK AFTER INSERT | BLOCK AFTER UPDATE | BLOCK BEFORE UPDATE | BLOCK BEFORE DELETE
    FunctionName   nvarchar(300)  NOT NULL,
    Arguments      nvarchar(1000) NOT NULL,
    CONSTRAINT PK_sec_LegacyRlsPredicate PRIMARY KEY (PolicyName, TableSchema, TableName, PredicateType)
);
GO
IF OBJECT_ID(N'sec.LegacyRlsShadow', N'U') IS NULL
CREATE TABLE sec.LegacyRlsShadow (
    TableSchema   sysname  NOT NULL,
    TableName     sysname  NOT NULL,
    ShadowSchema  sysname  NOT NULL,
    CONSTRAINT PK_sec_LegacyRlsShadow PRIMARY KEY (TableSchema, TableName)
);
GO
-- Object permissions of a protected table while it is moved to its shadow schema (ALTER SCHEMA … TRANSFER drops them): copied onto the view.
IF OBJECT_ID(N'sec.LegacyRlsPermission', N'U') IS NULL
CREATE TABLE sec.LegacyRlsPermission (
    TableSchema     sysname        NOT NULL,
    TableName       sysname        NOT NULL,
    StateDesc       nvarchar(60)   NOT NULL,
    PermissionName  nvarchar(128)  NOT NULL,
    ColumnName      sysname        NULL,
    Grantee         sysname        NOT NULL
);
GO
-- ------------------------------------------------------------------------------------------------ session context
IF OBJECT_ID(N'sec.usp_set_session_context', N'P') IS NULL EXEC(N'CREATE PROCEDURE sec.usp_set_session_context AS RETURN 0');
GO
-- Same parameters and semantics as sys.sp_set_session_context: @read_only = 1 makes the key unchangeable for the rest of the connection.
-- A connection is identified by @@SPID + the login_time of the session (renewed by every reset of a pooled connection): a context can be started
-- only once per login_time when it holds a read-only key, so code running later on the same connection cannot replace a read-only tenant, not
-- even after SET CONTEXT_INFO (error 50665; DbSession retries on a fresh reset). The random Nonce, also written to CONTEXT_INFO, makes a row
-- left by the previous user of the session invisible after the reset (CONTEXT_INFO is cleared by sp_reset_connection).
ALTER PROCEDURE sec.usp_set_session_context
    @key        sysname,
    @value      sql_variant,
    @read_only  bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @key IS NULL OR @key = N'' THROW 50663, N'sec.usp_set_session_context: @key is required.', 1;
    DECLARE @spid smallint = @@SPID, @ci varbinary(128) = CONTEXT_INFO(), @lt datetime, @nonce varbinary(128), @rowLt datetime;
    SELECT @lt = login_time FROM sys.dm_exec_sessions WHERE session_id = @@SPID;
    IF @lt IS NULL THROW 50666, N'sec.usp_set_session_context: the login time of this session cannot be read.', 1;
    SELECT @nonce = Nonce, @rowLt = LoginTime FROM sec.SessionContext WHERE Spid = @spid;
    IF NOT (@nonce IS NOT NULL AND @rowLt IS NOT NULL AND @lt IS NOT NULL AND @ci IS NOT NULL AND @rowLt = @lt AND @ci = @nonce)
    BEGIN
        IF @nonce IS NOT NULL AND @rowLt = @lt AND EXISTS (SELECT 1 FROM sec.SessionValue WHERE Spid = @spid AND IsReadOnly = 1)
            THROW 50665, N'The session context of this connection is read-only and was already set (sec.usp_set_session_context).', 1;
        DELETE sec.SessionValue WHERE Spid = @spid;
        DELETE sec.SessionContext WHERE Spid = @spid;
        SET @nonce = CRYPT_GEN_RANDOM(16);
        SET CONTEXT_INFO @nonce;
        SET @nonce = CONTEXT_INFO();   -- as the session returns it (padded to 128 bytes), so the predicates compare equal values
        INSERT sec.SessionContext (Spid, Nonce, LoginTime) VALUES (@spid, @nonce, @lt);
    END
    IF EXISTS (SELECT 1 FROM sec.SessionValue WHERE Spid = @spid AND Name = @key AND IsReadOnly = 1)
    BEGIN
        DECLARE @msg nvarchar(400) = N'Cannot set key ''' + @key + N''' in the session context. The key has been set as read_only for this session.';
        THROW 50664, @msg, 1;
    END
    UPDATE sec.SessionValue SET Value = @value, IsReadOnly = ISNULL(@read_only, 0) WHERE Spid = @spid AND Name = @key;
    IF @@ROWCOUNT = 0 INSERT sec.SessionValue (Spid, Name, Value, IsReadOnly) VALUES (@spid, @key, @value, ISNULL(@read_only, 0));
    IF @key = N'TenantId'
        UPDATE sec.SessionContext SET ContextTenantId = TRY_CAST(@value AS bigint) WHERE Spid = @spid
    ELSE IF @key = N'IsSystem'
        UPDATE sec.SessionContext SET IsSystem = TRY_CAST(@value AS bit) WHERE Spid = @spid
    ELSE IF @key = N'LegalEntityIds'
    BEGIN
        -- STRING_SPLIT(..., ',') + TRY_CAST(... AS bigint) of the native predicate, as a canonical ",id,id," list
        DECLARE @csv nvarchar(4000) = CAST(@value AS nvarchar(4000)), @list nvarchar(4000) = NULL, @x xml;
        IF @csv IS NOT NULL
        BEGIN
            SET @x = CAST(N'<i>' + REPLACE(REPLACE(REPLACE(REPLACE(@csv, N'&', N''), N'<', N''), N'>', N''), N',', N'</i><i>') + N'</i>' AS xml);
            SET @list = N',' + ISNULL((SELECT CAST(d.v AS nvarchar(20)) + N','
                                       FROM (SELECT DISTINCT TRY_CAST(i.n.value(N'.', N'nvarchar(50)') AS bigint) AS v FROM @x.nodes(N'/i') i(n)) d
                                       WHERE d.v IS NOT NULL ORDER BY d.v FOR XML PATH(N'')), N'');
        END
        UPDATE sec.SessionContext SET LegalEntityList = @list WHERE Spid = @spid;
    END
END;
GO
IF OBJECT_ID(N'sec.usp_set_data_context', N'P') IS NULL EXEC(N'CREATE PROCEDURE sec.usp_set_data_context AS RETURN 0');
GO
-- DbSession: the whole data context in one round trip, every key read-only (as SessionContextWriter does natively).
ALTER PROCEDURE sec.usp_set_data_context
    @TenantId bigint, @LegalEntityIds nvarchar(4000), @UserId bigint, @IsSystem bit, @CorrelationId nvarchar(64)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    EXEC sec.usp_set_session_context N'TenantId', @TenantId, 1;
    EXEC sec.usp_set_session_context N'LegalEntityIds', @LegalEntityIds, 1;
    EXEC sec.usp_set_session_context N'UserId', @UserId, 1;
    EXEC sec.usp_set_session_context N'IsSystem', @IsSystem, 1;
    EXEC sec.usp_set_session_context N'CorrelationId', @CorrelationId, 1;
END;
GO
IF OBJECT_ID(N'sec.fn_session_context', N'FN') IS NULL EXEC(N'CREATE FUNCTION sec.fn_session_context() RETURNS int AS BEGIN RETURN 0 END');
GO
-- SESSION_CONTEXT(@key): NULL when the key is not set or the context row is not this connection's.
ALTER FUNCTION sec.fn_session_context (@key sysname) RETURNS sql_variant
AS
BEGIN
    RETURN (SELECT v.Value FROM sec.SessionContext c JOIN sec.SessionValue v ON v.Spid = c.Spid AND v.Name = @key
            WHERE c.Spid = @@SPID AND c.Nonce = CONTEXT_INFO());
END;
GO
-- ------------------------------------------------------------------------------------------------ JSON
IF OBJECT_ID(N'dbo.LandBaseIsJson', N'FN') IS NULL EXEC (N'
CREATE FUNCTION dbo.LandBaseIsJson (@s nvarchar(max)) RETURNS int WITH SCHEMABINDING AS
BEGIN
    -- Stand-in for ISJSON in CHECK constraints: NULL stays NULL, a value that starts and ends like a JSON object or array gives 1
    -- (lighter than ISJSON, which also parses the content; the application only writes serialized JSON there).
    IF @s IS NULL RETURN NULL;
    DECLARE @t nvarchar(max) = LTRIM(RTRIM(REPLACE(REPLACE(REPLACE(@s, NCHAR(9), N'' ''), NCHAR(10), N'' ''), NCHAR(13), N'' '')));
    IF (LEFT(@t, 1) = N''{'' AND RIGHT(@t, 1) = N''}'') OR (LEFT(@t, 1) = N''['' AND RIGHT(@t, 1) = N'']'') RETURN 1;
    RETURN 0;
END');
GO
IF OBJECT_ID(N'dbo.LandBaseJsonUnescape', N'FN') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonUnescape() RETURNS int AS BEGIN RETURN 0 END');
GO
-- The text of a JSON string body (between the quotes).
ALTER FUNCTION dbo.LandBaseJsonUnescape (@s nvarchar(max)) RETURNS nvarchar(max)
AS
BEGIN
    IF @s IS NULL OR CHARINDEX(N'\', @s) = 0 RETURN @s;
    DECLARE @r nvarchar(max) = N'', @p int = 1, @b int, @c nchar(1), @n int = DATALENGTH(@s) / 2;
    WHILE 1 = 1
    BEGIN
        SET @b = CHARINDEX(N'\', @s, @p);
        IF @b = 0 OR @b >= @n BEGIN SET @r = @r + SUBSTRING(@s, @p, @n - @p + 1); BREAK; END
        SET @c = SUBSTRING(@s, @b + 1, 1);
        SET @r = @r + SUBSTRING(@s, @p, @b - @p) + CASE @c
            WHEN N'b' THEN NCHAR(8) WHEN N'f' THEN NCHAR(12) WHEN N'n' THEN NCHAR(10) WHEN N'r' THEN NCHAR(13) WHEN N't' THEN NCHAR(9)
            WHEN N'u' THEN ISNULL(NCHAR(CONVERT(int, CONVERT(varbinary(2), CAST(SUBSTRING(@s, @b + 2, 4) AS varchar(4)), 2))), N'')
            ELSE @c END;   -- \" \\ \/
        SET @p = @b + CASE WHEN @c = N'u' THEN 6 ELSE 2 END;
        IF @p > @n BREAK;
    END
    RETURN @r;
END;
GO
IF OBJECT_ID(N'dbo.LandBaseJsonStringEnd', N'FN') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonStringEnd() RETURNS int AS BEGIN RETURN 0 END');
GO
-- Position of the quote closing the JSON string that opens at @p (0 when there is none).
ALTER FUNCTION dbo.LandBaseJsonStringEnd (@s nvarchar(max), @p int) RETURNS int
AS
BEGIN
    DECLARE @e int = @p, @b int;
    WHILE 1 = 1
    BEGIN
        SET @e = CHARINDEX(N'"', @s, @e + 1);
        IF @e = 0 RETURN 0;
        SET @b = 0;
        WHILE @e - 1 - @b > @p AND SUBSTRING(@s, @e - 1 - @b, 1) = N'\' SET @b += 1;
        IF @b % 2 = 0 RETURN @e;
    END
    RETURN 0;
END;
GO
IF OBJECT_ID(N'dbo.LandBaseJsonContainerEnd', N'FN') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonContainerEnd() RETURNS int AS BEGIN RETURN 0 END');
GO
-- Position of the bracket closing the object / array that opens at @p (0 when there is none).
ALTER FUNCTION dbo.LandBaseJsonContainerEnd (@s nvarchar(max), @p int) RETURNS int
AS
BEGIN
    DECLARE @n int = DATALENGTH(@s) / 2, @d int = 0, @c nchar(1), @i int = @p;
    WHILE @i <= @n
    BEGIN
        SET @c = SUBSTRING(@s, @i, 1);
        IF @c = N'"' BEGIN SET @i = dbo.LandBaseJsonStringEnd(@s, @i); IF @i = 0 RETURN 0; END
        ELSE IF @c = N'{' OR @c = N'[' SET @d += 1
        ELSE IF @c = N'}' OR @c = N']' BEGIN SET @d -= 1; IF @d = 0 RETURN @i; END
        SET @i += 1;
    END
    RETURN 0;
END;
GO
IF OBJECT_ID(N'dbo.LandBaseOpenJson', N'TF') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseOpenJson() RETURNS @t TABLE (x int) AS BEGIN RETURN END');
GO
-- OPENJSON(@json) with the default schema: one row per member of the top-level object (or element of the array) – [key] (property name or
-- 0-based index), [value] (text of a string, number, true / false; JSON text of an object / array; NULL for null), [type] (0 null, 1 string,
-- 2 number, 3 true/false, 4 array, 5 object). Anything that is not an object / array – or malformed JSON – gives no row (OPENJSON would fail).
ALTER FUNCTION dbo.LandBaseOpenJson (@json nvarchar(max))
RETURNS @t TABLE ([key] nvarchar(4000) COLLATE Latin1_General_BIN2 NOT NULL, [value] nvarchar(max) NULL, [type] tinyint NOT NULL)
AS
BEGIN
    IF @json IS NULL RETURN;
    DECLARE @n int = DATALENGTH(@json) / 2, @p int = 1, @c nchar(1), @obj bit, @idx int = 0, @k nvarchar(4000), @v nvarchar(max), @ty tinyint,
            @e int, @ws nvarchar(4) = N' ' + NCHAR(9) + NCHAR(10) + NCHAR(13), @end nvarchar(10);
    SET @end = N',}]' + @ws;
    WHILE @p <= @n AND CHARINDEX(SUBSTRING(@json, @p, 1), @ws) > 0 SET @p += 1;
    SET @c = SUBSTRING(@json, @p, 1);
    IF @c = N'{' SET @obj = 1 ELSE IF @c = N'[' SET @obj = 0 ELSE RETURN;
    SET @p += 1;
    WHILE 1 = 1
    BEGIN
        WHILE @p <= @n AND CHARINDEX(SUBSTRING(@json, @p, 1), @ws) > 0 SET @p += 1;
        IF @p > @n RETURN;
        SET @c = SUBSTRING(@json, @p, 1);
        IF @c = N'}' OR @c = N']' RETURN;
        IF @obj = 1
        BEGIN
            IF @c <> N'"' RETURN;
            SET @e = dbo.LandBaseJsonStringEnd(@json, @p);
            IF @e = 0 RETURN;
            SET @k = dbo.LandBaseJsonUnescape(SUBSTRING(@json, @p + 1, @e - @p - 1));
            SET @p = @e + 1;
            WHILE @p <= @n AND CHARINDEX(SUBSTRING(@json, @p, 1), @ws) > 0 SET @p += 1;
            IF SUBSTRING(@json, @p, 1) <> N':' RETURN;
            SET @p += 1;
            WHILE @p <= @n AND CHARINDEX(SUBSTRING(@json, @p, 1), @ws) > 0 SET @p += 1;
            SET @c = SUBSTRING(@json, @p, 1);
        END
        ELSE SET @k = CAST(@idx AS nvarchar(20));
        IF @c = N'"'
        BEGIN
            SET @e = dbo.LandBaseJsonStringEnd(@json, @p);
            IF @e = 0 RETURN;
            SELECT @v = dbo.LandBaseJsonUnescape(SUBSTRING(@json, @p + 1, @e - @p - 1)), @ty = 1, @p = @e + 1;
        END
        ELSE IF @c = N'{' OR @c = N'['
        BEGIN
            SET @e = dbo.LandBaseJsonContainerEnd(@json, @p);
            IF @e = 0 RETURN;
            SELECT @v = SUBSTRING(@json, @p, @e - @p + 1), @ty = CASE WHEN @c = N'{' THEN 5 ELSE 4 END, @p = @e + 1;
        END
        ELSE
        BEGIN
            SET @e = @p;
            WHILE @e <= @n AND CHARINDEX(SUBSTRING(@json, @e, 1), @end) = 0 SET @e += 1;
            SET @v = SUBSTRING(@json, @p, @e - @p);
            IF @v = N'' RETURN;
            SET @p = @e;
            SET @ty = CASE WHEN @v = N'null' COLLATE Latin1_General_BIN2 THEN 0
                           WHEN @v IN (N'true' COLLATE Latin1_General_BIN2, N'false' COLLATE Latin1_General_BIN2) THEN 3 ELSE 2 END;
            IF @ty = 0 SET @v = NULL;
        END
        INSERT @t ([key], [value], [type]) VALUES (@k, @v, @ty);
        SET @idx += 1;
        WHILE @p <= @n AND CHARINDEX(SUBSTRING(@json, @p, 1), @ws) > 0 SET @p += 1;
        IF SUBSTRING(@json, @p, 1) = N',' SET @p += 1 ELSE RETURN;
    END
    RETURN;
END;
GO
IF OBJECT_ID(N'dbo.LandBaseJsonPathItem', N'TF') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonPathItem() RETURNS @t TABLE (x int) AS BEGIN RETURN END');
GO
-- The item at a JSON path ($, $.a.b, $."a b", $.list[2]; "lax " / "strict " prefixes accepted, both treated as lax): [value] / [type] as
-- dbo.LandBaseOpenJson. No row when the path does not exist.
ALTER FUNCTION dbo.LandBaseJsonPathItem (@json nvarchar(max), @path nvarchar(4000))
RETURNS @t TABLE ([value] nvarchar(max) NULL, [type] tinyint NOT NULL)
AS
BEGIN
    IF @json IS NULL OR @path IS NULL RETURN;
    DECLARE @p int, @n int, @seg nvarchar(4000), @cur nvarchar(max) = @json, @ty tinyint, @e int, @c nchar(1), @first nchar(1);
    SET @path = LTRIM(RTRIM(@path));
    IF LEFT(@path, 4) = N'lax ' SET @path = LTRIM(SUBSTRING(@path, 5, 4000))
    ELSE IF LEFT(@path, 7) = N'strict ' SET @path = LTRIM(SUBSTRING(@path, 8, 4000));
    IF LEFT(@path, 1) <> N'$' RETURN;
    SET @first = LEFT(LTRIM(REPLACE(REPLACE(REPLACE(LEFT(@json, 100), NCHAR(9), N' '), NCHAR(10), N' '), NCHAR(13), N' ')), 1);
    SET @ty = CASE @first WHEN N'{' THEN 5 WHEN N'[' THEN 4 ELSE NULL END;
    IF @ty IS NULL RETURN;
    SET @p = 2;
    SET @n = LEN(@path);
    WHILE @p <= @n
    BEGIN
        SET @c = SUBSTRING(@path, @p, 1);
        IF @c = N'.'
        BEGIN
            IF @ty <> 5 RETURN;
            IF SUBSTRING(@path, @p + 1, 1) = N'"'
            BEGIN
                SET @e = CHARINDEX(N'"', @path, @p + 2);
                IF @e = 0 RETURN;
                SET @seg = SUBSTRING(@path, @p + 2, @e - @p - 2);
                SET @p = @e + 1;
            END
            ELSE
            BEGIN
                SET @e = @p + 1;
                WHILE @e <= @n AND SUBSTRING(@path, @e, 1) NOT IN (N'.', N'[') SET @e += 1;
                SET @seg = SUBSTRING(@path, @p + 1, @e - @p - 1);
                SET @p = @e;
            END
        END
        ELSE IF @c = N'['
        BEGIN
            IF @ty <> 4 RETURN;
            SET @e = CHARINDEX(N']', @path, @p);
            IF @e = 0 RETURN;
            SET @seg = LTRIM(RTRIM(SUBSTRING(@path, @p + 1, @e - @p - 1)));
            SET @p = @e + 1;
        END
        ELSE RETURN;
        SET @ty = NULL;
        SELECT TOP (1) @cur = j.[value], @ty = j.[type] FROM dbo.LandBaseOpenJson(@cur) j WHERE j.[key] = @seg;
        IF @ty IS NULL RETURN;
    END
    INSERT @t ([value], [type]) VALUES (@cur, @ty);
    RETURN;
END;
GO
IF OBJECT_ID(N'dbo.LandBaseJsonValue', N'FN') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonValue() RETURNS int AS BEGIN RETURN 0 END');
GO
-- JSON_VALUE (lax): the scalar at the path as nvarchar(4000); NULL for null, objects, arrays, a missing path or a value over 4000 characters.
ALTER FUNCTION dbo.LandBaseJsonValue (@json nvarchar(max), @path nvarchar(4000)) RETURNS nvarchar(4000)
AS
BEGIN
    RETURN (SELECT CASE WHEN i.[type] IN (1, 2, 3) AND LEN(i.[value]) <= 4000 THEN CAST(i.[value] AS nvarchar(4000)) END
            FROM dbo.LandBaseJsonPathItem(@json, @path) i);
END;
GO
IF OBJECT_ID(N'dbo.LandBaseJsonQuery', N'FN') IS NULL EXEC(N'CREATE FUNCTION dbo.LandBaseJsonQuery() RETURNS int AS BEGIN RETURN 0 END');
GO
-- JSON_QUERY (lax): the object / array at the path as JSON text; NULL for scalars or a missing path.
ALTER FUNCTION dbo.LandBaseJsonQuery (@json nvarchar(max), @path nvarchar(4000)) RETURNS nvarchar(max)
AS
BEGIN
    RETURN (SELECT CASE WHEN i.[type] IN (4, 5) THEN i.[value] END FROM dbo.LandBaseJsonPathItem(@json, @path) i);
END;
GO
