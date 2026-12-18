using Dapper;

namespace LandBase.IntegrationTests;

/// <summary>ADR-096 test helper: an active sales transaction in DEPOSITED for a CRM opportunity (inserted by the administrator, RLS context set).</summary>
internal static class DealSeed
{
    public static async Task<long> DepositedForOpportunityAsync(SqlFixture db, string tenantCode, long legalEntityId, long opportunityId)
    {
        await using var sys = new Microsoft.Data.SqlClient.SqlConnection(db.AdminDbConnectionString);
        var tenantId = await sys.ExecuteScalarAsync<long>("SELECT Id FROM core.Tenant WHERE TenantCode = @tenantCode", new { tenantCode });
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        return await db.AsTenantAdminAsync(tenantId, [legalEntityId], c => c.ExecuteScalarAsync<long>("""
            DECLARE @p bigint, @cust bigint, @owner bigint, @sub bigint, @pt bigint, @prop bigint;
            SELECT @p = ProjectId, @cust = CustomerId, @owner = OwnerUserId FROM crm.Opportunity WHERE Id = @opp;
            INSERT prj.Subdivision (TenantId, LegalEntityId, ProjectId, SubdivisionCode, SubdivisionName, SubdivisionType)
                VALUES (@t, @le, @p, 'S' + @sfx, N'Khu thử', 'ZONE'); SET @sub = SCOPE_IDENTITY();
            INSERT prop.PropertyType (TenantId, TypeCode, TypeName, Category, IsResidential, DefaultAreaBasis)
                VALUES (@t, 'T' + @sfx, N'Căn hộ', 'APARTMENT', 1, 'LUMPSUM'); SET @pt = SCOPE_IDENTITY();
            INSERT prop.Property (TenantId, LegalEntityId, ProjectId, SubdivisionId, PropertyCode, PropertyTypeId, PriceAreaBasis)
                VALUES (@t, @le, @p, @sub, 'P' + @sfx, @pt, 'LUMPSUM'); SET @prop = SCOPE_IDENTITY();
            INSERT sal.[Transaction] (TenantId, LegalEntityId, TransactionNo, ProjectId, SubdivisionId, PropertyId, PrimaryCustomerId, SalesChannel,
                SalesUserId, OpportunityId, Status, IsActive, StatusChangedAt)
                OUTPUT inserted.Id
                VALUES (@t, @le, 'GD' + @sfx, @p, @sub, @prop, @cust, 'DIRECT', @owner, @opp, 'DEPOSITED', 1, SYSUTCDATETIME());
            """, new { t = tenantId, le = legalEntityId, opp = opportunityId, sfx = suffix }));
    }
}
