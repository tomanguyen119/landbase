using System.Text.Json.Nodes;
using LandBase.Platform.Authorization;

namespace LandBase.UnitTests;

/// <summary>ADR-103: the activity log never shows personal data, secrets or ciphertexts in clear, and lists only the fields that changed.</summary>
public sealed class AuditLogMaskTests
{
    [Fact]
    public void Personal_data_secrets_and_ciphertexts_are_masked_other_values_stay()
    {
        var node = AuditLogViewer.Mask(JsonNode.Parse("""
            {"fullName":"Nguyễn Văn A","phone":"0912345678","email":"nguyen.van.a@gmail.com","idNumber":"079123456734","passwordHash":"abc",
             "dateOfBirth":"1990-05-01","phoneMasked":"09******78","token":"t0ken","amount":1200000,
             "blob":"AQRrMDAxq1c3dYs8Jm0QpXz9Yy2LkQ1vR0bVwX4nN8sT5uE=","contacts":[{"phone":"+84987654321"}],
             "taxCode":"0101234567","registeredAddress":"12 Lê Lợi, TP. Hồ Chí Minh"}
            """))!.AsObject();
        Assert.Equal("Nguyễn Văn A", node["fullName"]!.GetValue<string>());
        Assert.Equal("09******78", node["phone"]!.GetValue<string>());
        Assert.Equal("n***@g***.com", node["email"]!.GetValue<string>());
        Assert.Equal("0791******34", node["idNumber"]!.GetValue<string>());
        Assert.Equal("***", node["passwordHash"]!.GetValue<string>());
        Assert.Equal("***", node["dateOfBirth"]!.GetValue<string>());
        Assert.Equal("***", node["token"]!.GetValue<string>());
        Assert.Equal("09******78", node["phoneMasked"]!.GetValue<string>());
        Assert.Equal(1200000, node["amount"]!.GetValue<int>());
        Assert.Equal("[đã mã hoá]", node["blob"]!.GetValue<string>());
        Assert.Equal("09******21", node["contacts"]![0]!["phone"]!.GetValue<string>());
        Assert.Equal("0101234567", node["taxCode"]!.GetValue<string>());   // a company's tax code and address are not personal data
        Assert.Equal("12 Lê Lợi, TP. Hồ Chí Minh", node["registeredAddress"]!.GetValue<string>());
    }

    [Fact]
    public void Changes_list_only_fields_that_differ()
    {
        var changes = AuditLogViewer.Changes(JsonNode.Parse("""{"a":1,"b":"x","c":null}"""), JsonNode.Parse("""{"a":1,"b":"y","d":true}"""));
        Assert.Equal(["b", "d"], changes.Select(c => c.Field).ToArray());
        Assert.Equal("x", changes[0].Before!.GetValue<string>());
        Assert.Single(AuditLogViewer.Changes(null, JsonNode.Parse("""{"code":"X"}""")));
        Assert.Empty(AuditLogViewer.Changes(null, null));
    }
}
