using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using LandBase.Modules.Contract;
using LandBase.Platform.Abstractions;
using LandBase.Platform.Documents;
using LandBase.SharedKernel;

namespace LandBase.UnitTests;

/// <summary>ADR-085: amounts in Vietnamese words, the .docx merge engine (split runs, repeating rows / paragraphs, validation) and formatting.</summary>
public sealed class DocumentGenerationTests
{
    [Theory]
    [InlineData("0", "Không đồng")]
    [InlineData("1", "Một đồng")]
    [InlineData("10", "Mười đồng")]
    [InlineData("11", "Mười một đồng")]
    [InlineData("15", "Mười lăm đồng")]
    [InlineData("21", "Hai mươi mốt đồng")]
    [InlineData("24", "Hai mươi tư đồng")]
    [InlineData("14", "Mười bốn đồng")]
    [InlineData("25", "Hai mươi lăm đồng")]
    [InlineData("100", "Một trăm đồng")]
    [InlineData("105", "Một trăm linh năm đồng")]
    [InlineData("110", "Một trăm mười đồng")]
    [InlineData("1000", "Một nghìn đồng")]
    [InlineData("1005", "Một nghìn không trăm linh năm đồng")]
    [InlineData("1021", "Một nghìn không trăm hai mươi mốt đồng")]
    [InlineData("1000005", "Một triệu không trăm linh năm đồng")]
    [InlineData("2050000", "Hai triệu không trăm năm mươi nghìn đồng")]
    [InlineData("1200000000", "Một tỷ hai trăm triệu đồng")]
    [InlineData("1000000005", "Một tỷ không trăm linh năm đồng")]
    [InlineData("1000000000000", "Một nghìn tỷ đồng")]
    [InlineData("3456789012", "Ba tỷ bốn trăm năm mươi sáu triệu bảy trăm tám mươi chín nghìn không trăm mười hai đồng")]
    [InlineData("1000000000000000000", "Một tỷ tỷ đồng")]
    [InlineData("-21", "Âm hai mươi mốt đồng")]
    [InlineData("1234.5", "Một nghìn hai trăm ba mươi lăm đồng")]
    public void Vnd_amounts_are_read_in_vietnamese(string amount, string words) =>
        Assert.Equal(words, VietnameseNumberWords.ToVndWords(decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>ADR-096: regional variants are options; the grammar ("mốt", "lăm", the zero group) stays fixed.</summary>
    [Fact]
    public void Number_words_options_change_only_the_regional_variants()
    {
        var south = new VietnameseNumberWordsOptions(Zero: "lẻ", Thousand: "ngàn", FourAfterTens: "bốn");
        Assert.Equal("Một ngàn không trăm lẻ năm đồng", VietnameseNumberWords.ToVndWords(1005m, south));
        Assert.Equal("Hai mươi bốn ngàn không trăm hai mươi mốt đồng", VietnameseNumberWords.ToVndWords(24021m, south));
        Assert.Equal("Hai mươi tư nghìn không trăm hai mươi lăm đồng", VietnameseNumberWords.ToVndWords(24025m));
        Assert.Equal("Một ngàn tỷ đồng", VietnameseNumberWords.ToVndWords(1_000_000_000_000m, south));
        // an invalid choice falls back to the default, never to free text
        Assert.Equal("Một trăm linh bốn đồng", VietnameseNumberWords.ToVndWords(104m, new VietnameseNumberWordsOptions(Zero: "xyz")));
    }

    private static readonly DocxTemplateEngine Engine = new();

    /// <summary>A .docx whose body holds the given elements.</summary>
    internal static byte[] Docx(params OpenXmlElement[] body)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(body));
            main.Document.Save();
        }
        return ms.ToArray();
    }

    /// <summary>A paragraph made of several runs (as Word splits text: spell-check, bold, revisions).</summary>
    internal static Paragraph P(params string[] runs) =>
        new(runs.Select((t, i) => new Run(i % 2 == 1 ? new RunProperties(new Bold()) : new RunProperties(), new Text(t) { Space = SpaceProcessingModeValues.Preserve })));

    private static TableRow Row(params string[] cells) => new(cells.Select(c => new TableCell(P(c))));

    private static List<string> Paragraphs(byte[] docx)
    {
        using var ms = new MemoryStream(docx);
        using var doc = WordprocessingDocument.Open(ms, false);
        return doc.MainDocumentPart!.Document.Body!.Descendants<Paragraph>().Select(p => string.Concat(p.Descendants<Text>().Select(t => t.Text))).ToList();
    }

    private static DocxMergeData Data(Dictionary<string, string> values, Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>? blocks = null) =>
        new(values, blocks ?? new Dictionary<string, IReadOnlyList<IReadOnlyDictionary<string, string>>>());

    [Fact]
    public void A_field_split_across_runs_is_found_and_replaced_keeping_the_first_runs_formatting()
    {
        var docx = Docx(P("Bên mua: {", "{buyer.full", "Name}", "} – mã {{buyer.code}}."), P("Giá: {{price.totalPrice}} (", "{{price.totalPrice.words}}", ")"));
        var inspection = Engine.Inspect(docx);
        Assert.Empty(inspection.Errors);
        Assert.Equal(["buyer.code", "buyer.fullName", "price.totalPrice", "price.totalPrice.words"], inspection.Fields);

        var merged = Engine.Merge(docx, Data(new()
        {
            ["buyer.fullName"] = "Nguyễn Văn A", ["buyer.code"] = "KH001", ["price.totalPrice"] = "1.200.000.000",
            ["price.totalPrice.words"] = "Một tỷ hai trăm triệu đồng",
        }));
        Assert.Equal(["Bên mua: Nguyễn Văn A – mã KH001.", "Giá: 1.200.000.000 (Một tỷ hai trăm triệu đồng)"], Paragraphs(merged));
        Assert.Empty(Engine.Inspect(merged).Fields);   // nothing left to merge
    }

    [Fact]
    public void A_block_in_a_table_row_repeats_the_row_once_per_item()
    {
        var table = new Table(Row("Đợt", "Hạn", "Số tiền"), Row("{{#installments}}{{seqNo}}", "{{dueDate}}", "{{amountDue}} ({{amountDue.words}}){{/installments}}"),
            Row("Tổng", "", "{{price.totalPrice}}"));
        var docx = Docx(P("Lịch thanh toán của {{contract.number}}"), table);
        var inspection = Engine.Inspect(docx);
        Assert.Empty(inspection.Errors);
        Assert.Equal(["amountDue", "amountDue.words", "dueDate", "seqNo"], inspection.Blocks["installments"]);
        Assert.Equal(["contract.number", "price.totalPrice"], inspection.Fields);

        IReadOnlyDictionary<string, string> R(string seq, string due, string amount, string words) =>
            new Dictionary<string, string> { ["seqNo"] = seq, ["dueDate"] = due, ["amountDue"] = amount, ["amountDue.words"] = words };
        var merged = Engine.Merge(docx, Data(new() { ["contract.number"] = "HD00000001", ["price.totalPrice"] = "300" },
            new() { ["installments"] = [R("1", "01/01/2027", "100", "Một trăm đồng"), R("2", "01/02/2027", "200", "Hai trăm đồng")] }));
        using var ms = new MemoryStream(merged);
        using var doc = WordprocessingDocument.Open(ms, false);
        var rows = doc.MainDocumentPart!.Document.Body!.Descendants<TableRow>()
            .Select(r => r.Descendants<TableCell>().Select(c => string.Concat(c.Descendants<Text>().Select(t => t.Text))).ToArray()).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal(["1", "01/01/2027", "100 (Một trăm đồng)"], rows[1]);
        Assert.Equal(["2", "01/02/2027", "200 (Hai trăm đồng)"], rows[2]);
        Assert.Equal(["Tổng", "", "300"], rows[3]);
    }

    [Fact]
    public void A_block_over_paragraphs_repeats_them_drops_marker_paragraphs_and_an_empty_list_leaves_nothing()
    {
        var docx = Docx(P("Các bên:"), P("{{#parties}}"), P("- {{fullName}} (", "{{role}})"), P("{{/parties}}"), P("Hết."));
        var rows = new List<IReadOnlyDictionary<string, string>>
        {
            new Dictionary<string, string> { ["fullName"] = "A", ["role"] = "Bên mua" },
            new Dictionary<string, string> { ["fullName"] = "B", ["role"] = "Đồng sở hữu" },
        };
        Assert.Equal(["Các bên:", "- A (Bên mua)", "- B (Đồng sở hữu)", "Hết."],
            Paragraphs(Engine.Merge(docx, Data(new(), new() { ["parties"] = rows }))));
        Assert.Equal(["Các bên:", "Hết."], Paragraphs(Engine.Merge(docx, Data(new(), new() { ["parties"] = [] }))));
    }

    [Fact]
    public void Malformed_templates_are_reported()
    {
        Assert.Contains(Engine.Inspect(Docx(P("Thiếu đóng {{buyer.fullName"))).Errors, e => e.Contains("chưa đóng"));
        Assert.Contains(Engine.Inspect(Docx(P("{{#parties}}"), P("{{fullName}}"))).Errors, e => e.Contains("chưa có thẻ đóng"));
        Assert.Contains(Engine.Inspect(Docx(P("{{#a}}{{#b}}x{{/b}}{{/a}}"))).Errors, e => e.Contains("Không lồng"));
        Assert.Contains(Engine.Inspect(Docx(P("{{#parties}}"), new Table(Row("{{/parties}}")))).Errors, e => e.Contains("cùng một dòng bảng"));
        Assert.Equal(["Không đọc được tệp Word (.docx)."], Engine.Inspect("not a zip"u8.ToArray()).Errors);
    }

    [Fact]
    public void A_macro_enabled_package_is_refused()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.MacroEnabledDocument))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(P("{{buyer.fullName}}")));
            main.Document.Save();
        }
        Assert.Contains(Engine.Inspect(ms.ToArray()).Errors, e => e.Contains("macro"));
    }

    [Fact]
    public void Values_are_inserted_as_text_with_line_breaks_never_as_markup()
    {
        var merged = Engine.Merge(Docx(P("{{legalEntity.address}}")), Data(new() { ["legalEntity.address"] = "<w:t>x</w:t>\nDòng 2" }));
        using var ms = new MemoryStream(merged);
        using var doc = WordprocessingDocument.Open(ms, false);
        var p = doc.MainDocumentPart!.Document.Body!.Elements<Paragraph>().Single();
        Assert.Equal(["<w:t>x</w:t>", "Dòng 2"], p.Descendants<Text>().Select(t => t.Text));
        Assert.Single(p.Descendants<Break>());
    }

    [Fact]
    public void Values_are_formatted_the_vietnamese_way_and_only_used_fields_are_kept_and_hashed()
    {
        var values = new MergeValues
        {
            ["price.totalPrice"] = 1_200_000_000m, ["contract.signedDate"] = new DateOnly(2026, 3, 5), ["buyer.fullName"] = "Trần Thị B",
            ["buyer.idNumber"] = "079123456789",
        };
        var blocks = new Dictionary<string, IReadOnlyList<MergeValues>>
        {
            ["installments"] = [new MergeValues { ["seqNo"] = 1, ["amountDue"] = 21m, ["dueDate"] = new DateOnly(2027, 1, 31) }],
            ["parties"] = [new MergeValues { ["fullName"] = "Trần Thị B", ["ownershipPct"] = 50m }],
        };
        var used = new MergeFieldsDto(["contract.signedDate", "price.totalPrice", "price.totalPrice.words", "buyer.fullName"],
            new Dictionary<string, IReadOnlyList<string>> { ["installments"] = ["amountDue", "amountDue.words", "dueDate", "seqNo"], ["parties"] = ["ownershipPct"] });
        var data = DocumentFormatter.Format(LandBase.Platform.Abstractions.GeneratedDocumentTypes.SaleContract, values, blocks, used);
        Assert.Equal("1.200.000.000", data.Values["price.totalPrice"]);
        Assert.Equal("Một tỷ hai trăm triệu đồng", data.Values["price.totalPrice.words"]);
        Assert.Equal("05/03/2026", data.Values["contract.signedDate"]);
        Assert.False(data.Values.ContainsKey("buyer.idNumber"));   // not used by the template ⇒ not part of the data or its hash
        var row = data.Blocks["installments"][0];
        Assert.Equal(("1", "21", "Hai mươi mốt đồng", "31/01/2027"), (row["seqNo"], row["amountDue"], row["amountDue.words"], row["dueDate"]));
        Assert.Equal("50%", data.Blocks["parties"][0]["ownershipPct"]);
        Assert.Equal(DocumentFormatter.Hash(data), DocumentFormatter.Hash(DocumentFormatter.Format(GeneratedDocumentTypes.SaleContract, values, blocks, used)));
        values["price.totalPrice"] = 1_200_000_001m;
        Assert.NotEqual(DocumentFormatter.Hash(data), DocumentFormatter.Hash(DocumentFormatter.Format(GeneratedDocumentTypes.SaleContract, values, blocks, used)));
    }

    [Fact]
    public void The_catalogue_marks_personal_data_adds_words_for_money_and_maps_custom_fields()
    {
        var fields = DocumentFieldCatalogue.Fields(GeneratedDocumentTypes.DepositAgreement);
        Assert.True(fields["buyer.idNumber"].Pii);
        Assert.False(fields["buyer.fullName"].Pii);
        Assert.Equal(MergeFieldKind.Text, fields["deposit.amount.words"].Kind);
        Assert.False(fields.ContainsKey("penalty.totalAmount"));   // type-specific group
        Assert.True(DocumentFieldCatalogue.Fields(GeneratedDocumentTypes.LatePenaltyNotice).ContainsKey("penalty.totalAmount.words"));
        Assert.True(DocumentFieldCatalogue.BlockFields(GeneratedDocumentTypes.PaymentNotice, "parties")["idNumber"].Pii);
        Assert.Equal(("PROPERTY", "HUONG"), DocumentFieldCatalogue.CustomField("cf.property.HUONG"));
        Assert.Equal(("CONTRACT", "NGAN_HANG"), DocumentFieldCatalogue.CustomField("cf.NGAN_HANG"));
        Assert.Null(DocumentFieldCatalogue.CustomField("buyer.fullName"));
        Assert.All(GeneratedDocumentTypes.All, t => Assert.True(DocumentFieldCatalogue.IsKnownType(t)));
    }
}
