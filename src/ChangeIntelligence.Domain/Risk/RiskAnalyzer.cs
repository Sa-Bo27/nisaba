using System.Globalization;
using ChangeIntelligence.Domain.Rules;

namespace ChangeIntelligence.Domain.Risk;

/// <summary>
/// Analyse déterministe du risque d'un ensemble de changements : mêmes fichiers et mêmes lignes, même score.
/// Aucun contenu n'est lu : seulement les chemins et les nombres de lignes calculés par Git.
/// </summary>
public sealed class RiskAnalyzer
{
    private readonly RiskProfile _profile;
    private readonly List<(RiskCategory Category, List<GlobPattern> Patterns)> _categories;
    private readonly List<GlobPattern> _tests;
    private readonly HashSet<string> _codeExtensions;

    public RiskAnalyzer(RiskProfile profile)
    {
        _profile = profile;
        _categories = [.. profile.Categories.Select(c => (c, c.Patterns.Select(p => new GlobPattern(p)).ToList()))];
        _tests = [.. profile.TestPatterns.Select(p => new GlobPattern(p))];
        _codeExtensions = new HashSet<string>(profile.CodeExtensions, StringComparer.OrdinalIgnoreCase);
    }

    public RiskProfile Profile => _profile;

    /// <param name="onProtectedBranch">Commit arrivé directement sur une branche protégée.</param>
    public RiskAssessment Analyze(ChangeSetKind kind, IReadOnlyList<FileDelta> files, bool onProtectedBranch = false)
    {
        var factors = new List<RiskFactor>();
        var added = files.Sum(f => f.Added ?? 0);
        var deleted = files.Sum(f => f.Deleted ?? 0);
        var lines = added + deleted;

        AddIfPositive(factors, RiskFactorCodes.Size, SizePoints(lines), new() { ["lines"] = Text(lines) });
        AddIfPositive(factors, RiskFactorCodes.Breadth, BreadthPoints(files.Count), new() { ["files"] = Text(files.Count) });

        // Une catégorie compte une fois par ensemble de changements, quel que soit le nombre de fichiers.
        var impacted = files.Select(f => new ImpactedFile(f.Path, f.Added, f.Deleted, CategoriesOf(f.Path), f.OriginalPath)).ToList();
        var categoryPoints = 0;
        foreach (var (category, _) in _categories)
        {
            var count = impacted.Count(f => f.Categories.Contains(category.Name));
            if (count > 0 && categoryPoints < RiskProfile.MaxCategoryPoints)
            {
                var points = Math.Min(category.Weight, RiskProfile.MaxCategoryPoints - categoryPoints);
                categoryPoints += points;
                factors.Add(new RiskFactor(RiskFactorCodes.Category, points, new Dictionary<string, string>
                {
                    ["category"] = category.Name,
                    ["files"] = Text(count),
                }));
            }
        }

        var binaries = files.Count(f => f.IsBinary);
        AddIfPositive(factors, RiskFactorCodes.Binary, binaries > 0 ? 5 : 0, new() { ["files"] = Text(binaries) });

        if (deleted > 200 && deleted > 2 * added)
        {
            factors.Add(new RiskFactor(RiskFactorCodes.MassDeletion, 5, new Dictionary<string, string> { ["lines"] = Text(deleted) }));
        }

        var codeFiles = files.Where(f => IsCode(f.Path) && !IsTest(f.Path)).ToList();
        var codeLines = codeFiles.Sum(f => f.Lines);
        if (codeLines > 100 && !files.Any(f => IsTest(f.Path)))
        {
            factors.Add(new RiskFactor(RiskFactorCodes.NoTests, 10, new Dictionary<string, string>
            {
                ["files"] = Text(codeFiles.Count),
                ["lines"] = Text(codeLines),
            }));
        }

        if (onProtectedBranch)
        {
            factors.Add(new RiskFactor(RiskFactorCodes.ProtectedBranch, 10, new Dictionary<string, string>()));
        }

        var score = Math.Clamp(factors.Sum(f => f.Points), 0, 100);
        var level = score >= _profile.HighThreshold ? RiskLevel.High : score >= _profile.MediumThreshold ? RiskLevel.Medium : RiskLevel.Low;

        var areas = impacted
            .GroupBy(f => AreaOf(f.Path), StringComparer.Ordinal)
            .Select(g => new ImpactedArea(g.Key, g.Count(), g.Sum(f => f.Added ?? 0), g.Sum(f => f.Deleted ?? 0)))
            .OrderByDescending(a => a.Added + a.Deleted)
            .ThenByDescending(a => a.Files)
            .ThenBy(a => a.Area, StringComparer.Ordinal)
            .ToList();

        // Fichiers les plus « lourds » d'abord ; les fichiers sensibles avant les autres à volume égal.
        var detailed = impacted
            .OrderByDescending(f => f.Categories.Count > 0)
            .ThenByDescending(f => (f.Added ?? 0) + (f.Deleted ?? 0))
            .ThenBy(f => f.Path, StringComparer.Ordinal)
            .Take(RiskAssessment.MaxImpactedFiles)
            .ToList();

        return new RiskAssessment(kind, score, level, files.Count, added, deleted, factors, areas, detailed);
    }

    /// <summary>Lignes modifiées : paliers, pour qu'un petit écart ne fasse pas varier le score.</summary>
    private static int SizePoints(int lines) => lines switch
    {
        < 50 => 0,
        < 200 => 8,
        < 500 => 15,
        < 1000 => 22,
        _ => 30,
    };

    private static int BreadthPoints(int files) => files switch
    {
        < 5 => 0,
        < 15 => 5,
        < 40 => 10,
        _ => 15,
    };

    /// <summary>
    /// Première catégorie qui correspond, dans l'ordre de la configuration (du plus spécifique au plus générique) :
    /// un workflow CI (.yml) compte comme « ci », pas aussi comme « configuration ».
    /// </summary>
    private List<string> CategoriesOf(string path) =>
        [.. _categories.Where(c => c.Patterns.Any(p => p.IsMatch(path))).Take(1).Select(c => c.Category.Name)];

    private bool IsTest(string path) => _tests.Any(p => p.IsMatch(path));

    private bool IsCode(string path) => _codeExtensions.Contains(Path.GetExtension(path));

    /// <summary>Dossier de premier niveau ; « / » pour les fichiers à la racine.</summary>
    private static string AreaOf(string path)
    {
        var slash = path.IndexOf('/');
        return slash <= 0 ? "/" : path[..slash];
    }

    private static void AddIfPositive(List<RiskFactor> factors, string code, int points, Dictionary<string, string> values)
    {
        if (points > 0)
        {
            factors.Add(new RiskFactor(code, points, values));
        }
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
