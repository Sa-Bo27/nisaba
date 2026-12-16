using ChangeIntelligence.Domain.Risk;

namespace ChangeIntelligence.Domain.Tests;

public class RiskAnalyzerTests
{
    private static readonly RiskAnalyzer Analyzer = new(new RiskProfile());

    private static FileDelta File(string path, int added, int deleted = 0) => new(path, added, deleted);

    private static int Points(RiskAssessment risk, string code) => risk.Factors.Where(f => f.Code == code).Sum(f => f.Points);

    [Fact]
    public void SmallChange_InOrdinaryCode_IsLowRisk_WithNoFactors()
    {
        var risk = Analyzer.Analyze(ChangeSetKind.WorkingTree, [File("src/app.cs", 10, 2), File("src/app.test.ts", 3)]);

        Assert.Equal((0, RiskLevel.Low), (risk.Score, risk.Level));
        Assert.Empty(risk.Factors);
        Assert.Equal((2, 13, 2), (risk.Files, risk.Added, risk.Deleted));
    }

    [Theory]
    [InlineData(49, 0)]
    [InlineData(50, 8)]
    [InlineData(499, 15)]
    [InlineData(999, 22)]
    [InlineData(5000, 30)]
    public void Size_UsesStableTiers(int lines, int expected)
    {
        var risk = Analyzer.Analyze(ChangeSetKind.Commit, [File("docs/guide.md", lines)]);

        Assert.Equal(expected, Points(risk, RiskFactorCodes.Size));
    }

    [Theory]
    [InlineData(4, 0)]
    [InlineData(5, 5)]
    [InlineData(15, 10)]
    [InlineData(40, 15)]
    public void Breadth_CountsFiles(int files, int expected)
    {
        var risk = Analyzer.Analyze(ChangeSetKind.Commit, [.. Enumerable.Range(0, files).Select(i => File($"docs/{i}.md", 1))]);

        Assert.Equal(expected, Points(risk, RiskFactorCodes.Breadth));
    }

    [Fact]
    public void SensitiveCategories_CountOncePerChangeSet_AndAreCapped()
    {
        var risk = Analyzer.Analyze(ChangeSetKind.Commit,
        [
            File(".github/workflows/ci.yml", 5),
            File(".github/workflows/release.yml", 5),
            File("src/Data/Migrations/20261101_Init.cs", 5),
            File("deploy/Dockerfile", 5),
            File("src/Auth/TokenService.cs", 5),
            File("package.json", 1),
        ]);

        var categories = risk.Factors.Where(f => f.Code == RiskFactorCodes.Category).ToList();
        Assert.Equal(RiskProfile.MaxCategoryPoints, categories.Sum(f => f.Points));
        Assert.Equal("2", categories.Single(f => f.Values["category"] == "ci").Values["files"]);
        Assert.Contains(risk.ImpactedFiles, f => f.Path == "src/Auth/TokenService.cs" && f.Categories.Contains("security"));
    }

    [Fact]
    public void CodeWithoutTests_AddsAFactor_ButNotWhenATestChanged()
    {
        FileDelta[] code = [File("src/Billing/Invoice.cs", 120, 10)];

        var untested = Analyzer.Analyze(ChangeSetKind.Commit, code);
        var tested = Analyzer.Analyze(ChangeSetKind.Commit, [.. code, File("tests/Billing/InvoiceTests.cs", 30)]);

        Assert.Equal(10, Points(untested, RiskFactorCodes.NoTests));
        Assert.Equal(0, Points(tested, RiskFactorCodes.NoTests));
    }

    [Fact]
    public void BinaryFiles_MassDeletion_AndProtectedBranch_AddTheirPoints()
    {
        var risk = Analyzer.Analyze(ChangeSetKind.Commit,
            [new FileDelta("assets/logo.png", null, null), File("legacy/old.md", 0, 900)], onProtectedBranch: true);

        Assert.Equal(5, Points(risk, RiskFactorCodes.Binary));
        Assert.Equal(5, Points(risk, RiskFactorCodes.MassDeletion));
        Assert.Equal(10, Points(risk, RiskFactorCodes.ProtectedBranch));
    }

    [Fact]
    public void LargeSensitiveChange_IsHighRisk_AndScoreIsCappedAt100()
    {
        var files = Enumerable.Range(0, 50).Select(i => File($"src/Service{i}.cs", 40)).ToList();
        files.Add(File(".github/workflows/deploy.yml", 30));
        files.Add(File("infra/main.tf", 30));
        files.Add(File("src/Security/Crypto.cs", 30));

        var risk = Analyzer.Analyze(ChangeSetKind.Commit, files, onProtectedBranch: true);

        Assert.Equal(RiskLevel.High, risk.Level);
        Assert.Equal(100, risk.Score);
    }

    [Fact]
    public void Thresholds_AreConfigurable()
    {
        var strict = new RiskAnalyzer(new RiskProfile { MediumThreshold = 5, HighThreshold = 8 });

        Assert.Equal(RiskLevel.High, strict.Analyze(ChangeSetKind.Commit, [File("docs/a.md", 60)]).Level);
    }

    [Fact]
    public void Areas_GroupByTopLevelFolder_HeaviestFirst()
    {
        var risk = Analyzer.Analyze(ChangeSetKind.WorkingTree,
            [File("src/a.cs", 10), File("src/b.cs", 30), File("docs/x.md", 5), File("README.md", 1)]);

        Assert.Equal(["src", "docs", "/"], risk.Areas.Select(a => a.Area));
        Assert.Equal(new ImpactedArea("src", 2, 40, 0), risk.Areas[0]);
    }

    [Fact]
    public void SameInput_GivesSameAssessment()
    {
        FileDelta[] files = [File(".github/workflows/ci.yml", 80), File("src/app.cs", 300, 20)];

        var first = Analyzer.Analyze(ChangeSetKind.Commit, files);
        var second = Analyzer.Analyze(ChangeSetKind.Commit, files);

        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Factors.Select(f => (f.Code, f.Points)), second.Factors.Select(f => (f.Code, f.Points)));
        Assert.Equal(first.ImpactedFiles.Select(f => f.Path), second.ImpactedFiles.Select(f => f.Path));
    }
}

public class RiskCategoryOrderTests
{
    [Theory]
    [InlineData(".github/workflows/ci.yml", "ci")]
    [InlineData("docker-compose.yml", "infrastructure")]
    [InlineData("config/app.yml", "configuration")]
    [InlineData("src/Auth/appsettings.json", "security")]
    public void EachFile_BelongsToItsFirstMatchingCategoryOnly(string path, string expected)
    {
        var risk = new RiskAnalyzer(new RiskProfile()).Analyze(ChangeSetKind.Commit, [new FileDelta(path, 1, 0)]);

        Assert.Equal([expected], Assert.Single(risk.ImpactedFiles).Categories);
        Assert.Single(risk.Factors, f => f.Code == RiskFactorCodes.Category);
    }
}
