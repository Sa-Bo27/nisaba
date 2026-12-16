using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ChangeIntelligence.Agent.Configuration;

namespace ChangeIntelligence.Agent.Tests;

/// <summary>
/// Le guide utilisateur (D32) suit le code : toute option de config.json est documentée dans les deux langues, et
/// les versions française et anglaise ont les mêmes pages, avec les mêmes sections. Une option ajoutée sans
/// documentation, ou une page traduite à moitié, fait échouer la CI.
/// </summary>
public sealed partial class UserGuideTests
{
    private static readonly string GuideRoot = FindGuide();

    public static TheoryData<string> Languages => new() { "fr", "en" };

    private static string FindGuide()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "docs", "guide");
            if (Directory.Exists(Path.Combine(candidate, "fr")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException("docs/guide introuvable au-dessus du dossier des tests.");
    }

    private static string[] Pages(string language) =>
        [.. Directory.GetFiles(Path.Combine(GuideRoot, language), "*.md").Select(Path.GetFileName).Order(StringComparer.Ordinal)!];

    /// <summary>Chemins JSON de toutes les options (ex. <c>rules.sensitiveFiles.patterns</c>, <c>risk.categories[].name</c>).</summary>
    public static IEnumerable<string> ConfigurationKeys(Type type, string prefix = "")
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var ignore = property.GetCustomAttribute<JsonIgnoreAttribute>();
            if (ignore is { Condition: JsonIgnoreCondition.Always } || property.GetMethod is null)
            {
                continue;
            }

            var name = prefix + JsonNamingPolicy.CamelCase.ConvertName(property.Name);
            var propertyType = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var element = propertyType.IsGenericType && propertyType.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)
                ? propertyType.GetGenericArguments()[0]
                : null;

            if (IsOptionsSection(propertyType))
            {
                foreach (var key in ConfigurationKeys(propertyType, name + "."))
                {
                    yield return key;
                }
            }
            else if (element is not null && IsOptionsSection(element))
            {
                yield return name;
                foreach (var key in ConfigurationKeys(element, name + "[]."))
                {
                    yield return key;
                }
            }
            else
            {
                yield return name;
            }
        }
    }

    private static bool IsOptionsSection(Type type) =>
        type.IsClass && type != typeof(string) && type.Namespace == typeof(AgentOptions).Namespace;

    [Fact]
    public void BothLanguages_HaveTheSamePages()
    {
        var fr = Pages("fr");
        var en = Pages("en");

        Assert.Equal(7, fr.Length);
        Assert.Equal(fr.Select(p => p[..3]), en.Select(p => p[..3]));
        Assert.All(fr.Concat(en), page => Assert.Matches(@"^\d\d-[a-z-]+\.md$", page));
    }

    [Fact]
    public void EachTranslatedPage_HasTheSameSections()
    {
        foreach (var (fr, en) in Pages("fr").Zip(Pages("en")))
        {
            var frText = File.ReadAllText(Path.Combine(GuideRoot, "fr", fr));
            var enText = File.ReadAllText(Path.Combine(GuideRoot, "en", en));

            Assert.True(Section().Matches(frText).Count == Section().Matches(enText).Count, $"{fr} et {en} n'ont pas le même nombre de sections (##).");
            Assert.True(Fence().Matches(frText).Count == Fence().Matches(enText).Count, $"{fr} et {en} n'ont pas le même nombre de blocs de code.");
            Assert.True(TableRow().Matches(frText).Count == TableRow().Matches(enText).Count, $"{fr} et {en} n'ont pas le même nombre de lignes de tableau.");
        }
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryConfigurationKey_IsDocumented(string language)
    {
        var page = Pages(language).Single(p => p.StartsWith("04-", StringComparison.Ordinal));
        var text = File.ReadAllText(Path.Combine(GuideRoot, language, page));
        var keys = ConfigurationKeys(typeof(AgentOptions)).ToList();

        Assert.Contains("retention.eventDays", keys);
        Assert.Contains("risk.categories[].weight", keys);
        Assert.Contains("logRetentionDays", keys);
        var missing = keys.Where(k => !text.Contains($"`{k}`", StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, $"Options absentes de {language}/{page} : {string.Join(", ", missing)}");
    }

    [Theory]
    [MemberData(nameof(Languages))]
    public void LinksBetweenPages_PointToExistingPages(string language)
    {
        var pages = Pages(language).ToHashSet(StringComparer.Ordinal);
        foreach (var page in pages)
        {
            foreach (Match link in PageLink().Matches(File.ReadAllText(Path.Combine(GuideRoot, language, page))))
            {
                Assert.True(pages.Contains(link.Groups[1].Value), $"{language}/{page} : lien vers {link.Groups[1].Value}, page inexistante.");
            }
        }
    }

    [GeneratedRegex(@"^## ", RegexOptions.Multiline)]
    private static partial Regex Section();

    [GeneratedRegex(@"^\s*```", RegexOptions.Multiline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"^\|", RegexOptions.Multiline)]
    private static partial Regex TableRow();

    [GeneratedRegex(@"\]\(([^)#:]+\.md)\)")]
    private static partial Regex PageLink();
}
