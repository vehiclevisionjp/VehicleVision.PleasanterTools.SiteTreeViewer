using VehicleVision.PleasanterTools.SiteTreeViewer.Core.Links;

namespace VehicleVision.PleasanterTools.SiteTreeViewer.Core.Tests;

public sealed class LinkExtractorTests
{
    [Fact]
    public void Linksと選択肢の双方からリンクを取り出し_同じ列と先は1本にまとめる()
    {
        const string json = """
            {"Links":[{"ColumnName":"ClassA","SiteId":6,"Lookups":[{"From":"Title","To":"ClassB"}]}],
             "Columns":[{"ColumnName":"ClassA","ChoicesText":"[[6]]"},
                        {"ColumnName":"ClassB","ChoicesText":"[[7,NoAddButton]]\n[[8]]\nただの選択肢"}]}
            """;
        var result = LinkExtractor.Extract(14, json);
        Assert.Null(result.Error);
        Assert.Equal(3, result.Relations.Count);
        var a = Assert.Single(result.Relations, r => r.ColumnName == "ClassA");
        Assert.Equal("Links", a.Origin);
        Assert.Equal(1, a.LookupCount);
        Assert.Equal([7L, 8L], result.Relations.Where(r => r.ColumnName == "ClassB").Select(r => r.TargetSiteId));
        Assert.All(result.Relations, r => Assert.Equal(14, r.SourceSiteId));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("""{"Columns":[]}""")]
    public void Linksが無い設定は_リンクなしで_エラーでもない(string? json)
    {
        var result = LinkExtractor.Extract(1, json);
        Assert.Empty(result.Relations);
        Assert.Null(result.Error);
    }

    [Theory]
    [InlineData("""{"Links":[{broken""")]
    [InlineData("[1,2]")]
    public void 壊れたJSONは_例外にせず_理由を返す(string json)
    {
        var result = LinkExtractor.Extract(1, json);
        Assert.Empty(result.Relations);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Fact]
    public void 組織_グループ_ユーザーへのリンク_サイトIDが0以下のリンクは取り出さない()
    {
        const string json = """
            {"Links":[{"ColumnName":"ClassA","TableName":"Users","SiteId":0},
                      {"ColumnName":"ClassB","SiteId":0},
                      {"ColumnName":"ClassC","SiteId":-3},
                      {"SiteId":5},
                      {"ColumnName":"ClassD","SiteId":"x"}]}
            """;
        Assert.Empty(LinkExtractor.Extract(1, json).Relations);
    }

    [Fact]
    public void 選択肢がJSON配列の形でも取り出す()
    {
        var json = """{"Columns":[{"ColumnName":"ClassA","ChoicesText":"[{\"SiteId\":9,\"Lookups\":[{\"From\":\"A\",\"To\":\"B\"}]}]"}]}""";
        var relation = Assert.Single(LinkExtractor.Extract(2, json).Relations);
        Assert.Equal(9, relation.TargetSiteId);
        Assert.Equal("ChoicesText", relation.Origin);
        Assert.Equal(1, relation.LookupCount);
    }

    [Fact]
    public void ルックアップの中身_From_To_種別_上書き_を取り出す()
    {
        const string json = """
            {"Links":[{"ColumnName":"ClassA","SiteId":6,"Lookups":[
                {"From":"Title","To":"ClassB"},
                {"From":"ClassC","To":"ClassD","Type":"DisplayName","Overwrite":false},
                {"From":"ClassE","To":"ClassF","Type":1},
                {"From":"NoTo"},
                {"From":1,"To":"X"},
                "x"]}]}
            """;
        var relation = Assert.Single(LinkExtractor.Extract(14, json).Relations);
        Assert.Equal(3, relation.LookupCount);
        Assert.Equal(new ErLookup("Title", "ClassB", "Value", true), relation.Lookups[0]);
        Assert.Equal(new ErLookup("ClassC", "ClassD", "DisplayName", false), relation.Lookups[1]);
        Assert.Equal("DisplayName", relation.Lookups[2].Type);
    }

    [Fact]
    public void Lookupsが配列でない_壊れている場合は_ルックアップなしで_例外にしない()
    {
        var relation = Assert.Single(LinkExtractor.Extract(1, """{"Links":[{"ColumnName":"ClassA","SiteId":6,"Lookups":"x"}]}""").Relations);
        Assert.Empty(relation.Lookups);
        Assert.Equal(0, relation.LookupCount);
    }

    [Fact]
    public void ChoicesTextのJSON配列の形でも_ルックアップの中身を取り出す()
    {
        var json = """{"Columns":[{"ColumnName":"ClassA","ChoicesText":"[{\"SiteId\":9,\"Lookups\":[{\"From\":\"A\",\"To\":\"B\"}]}]"}]}""";
        var relation = Assert.Single(LinkExtractor.Extract(2, json).Relations);
        Assert.Equal(new ErLookup("A", "B", "Value", true), Assert.Single(relation.Lookups));
    }

    [Fact]
    public void 点検は_存在しない先と削除済みの先を区別し_ERのサイトにはテーブルサイトだけを入れる()
    {
        var sites = new[]
        {
            new SiteNode(1, 0, "フォルダ", "Sites"),
            new SiteNode(2, 1, "受注", "Results"),
            new SiteNode(3, 1, "顧客", "Results"),
        };
        var candidates = new[] { new SiteSettingsRaw(2, "受注", "Results", null) };
        var relations = new[]
        {
            new ErRelation(2, "ClassA", 3, "Links", []),
            new ErRelation(2, "ClassB", 16, "Links", []),
            new ErRelation(2, "ClassC", 999, "ChoicesText", []),
            new ErRelation(2, "ClassD", 1, "ChoicesText", []),
        };
        var report = LinkInspector.Build(sites, candidates, relations, [], VehicleVision.PleasanterTools.SiteTreeViewer.Core.Trash.GoneSites.FromIds([16]));

        Assert.Equal(["Deleted", "Missing"], report.Broken.Select(b => b.Reason));
        Assert.Equal([16L, 999L], report.Broken.Select(b => b.TargetSiteId));
        Assert.Equal("受注", report.Broken[0].SourceTitle);
        Assert.Equal([2L, 3L], report.Entities.Select(e => e.SiteId));
        Assert.Equal(4, report.Relations.Count);
    }
}
