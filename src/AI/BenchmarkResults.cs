using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LocDex;

internal enum BenchmarkDepth { Quick, Standard, Extended }
internal enum BenchmarkCategory { Coding, MultiStep, ComputerUse, Tools, Files, Context, Recovery }
internal enum BenchmarkOutcome { Passed, Partial, Failed, Timeout, Invalid, ManualReview }
internal enum BenchmarkRunState { Running, Completed, Cancelled, Failed }

internal sealed record BenchmarkAttempt(string TestId, BenchmarkCategory Category, int Repeat,
    BenchmarkOutcome Outcome, double? VerifiedCredit, string Evidence,
    double ElapsedSeconds, int? GeneratedTokens = null, double? DecodeSeconds = null);

internal sealed record BenchmarkRun(Guid Id, string SuiteVersion, string Model, string Configuration,
    BenchmarkDepth Depth, DateTimeOffset Started, BenchmarkRunState State,
    BenchmarkAttempt[] Attempts, int ScoringVersion = BenchmarkScoring.Version);

internal sealed record BenchmarkSummary(double? Capability, double? VerifiedSuccessRate,
    double? DecodeTokensPerSecond, int Verified, int Expected,
    IReadOnlyDictionary<BenchmarkCategory, double> Categories);

internal static class BenchmarkScoring
{
    internal const int Version = 1;

    private static readonly (BenchmarkCategory Category, int Standard, int Quick, int Weight)[] Plan =
    [
        (BenchmarkCategory.Coding, 20, 4, 25),
        (BenchmarkCategory.MultiStep, 15, 3, 20),
        (BenchmarkCategory.ComputerUse, 15, 2, 15),
        (BenchmarkCategory.Tools, 15, 2, 15),
        (BenchmarkCategory.Files, 10, 2, 10),
        (BenchmarkCategory.Context, 10, 1, 10),
        (BenchmarkCategory.Recovery, 5, 1, 5)
    ];

    internal static bool MatchesSuite(BenchmarkDepth depth, IEnumerable<BenchmarkCategory> categories)
    {
        var counts = categories.ToLookup(category => category);
        return counts.Count == Plan.Length && Plan.All(row =>
            counts[row.Category].Count() == (depth == BenchmarkDepth.Quick ? row.Quick : row.Standard));
    }

    internal static BenchmarkSummary Summarize(BenchmarkRun run)
    {
        int repetitions = run.Depth == BenchmarkDepth.Extended ? 3 : 1;
        int ExpectedIn((BenchmarkCategory Category, int Standard, int Quick, int Weight) row)
            => (run.Depth == BenchmarkDepth.Quick ? row.Quick : row.Standard) * repetitions;

        var verified = run.Attempts.Where(HasCredit).ToArray();
        var pairedDecode = run.Attempts.Where(attempt => attempt.Outcome != BenchmarkOutcome.Invalid &&
            attempt.GeneratedTokens is > 0 && attempt.DecodeSeconds is > 0 and < double.PositiveInfinity).ToArray();
        var scores = new Dictionary<BenchmarkCategory, double>();
        foreach (var row in Plan.Where(_ => run.ScoringVersion == Version))
        {
            var group = verified.Where(attempt => attempt.Category == row.Category).ToArray();
            int expectedTests = ExpectedIn(row) / repetitions;
            var tests = group.GroupBy(attempt => attempt.TestId, StringComparer.Ordinal).ToArray();
            if (group.Length == ExpectedIn(row) && tests.Length == expectedTests &&
                tests.All(test => test.Select(attempt => attempt.Repeat).Order().SequenceEqual(Enumerable.Range(1, repetitions))))
                scores.Add(row.Category, 100 * group.Average(attempt => attempt.VerifiedCredit!.Value));
        }

        int expected = Plan.Sum(ExpectedIn);
        bool complete = Enum.IsDefined(run.Depth) && run.State == BenchmarkRunState.Completed &&
            run.Attempts.Length == expected && verified.Length == expected && scores.Count == Plan.Length &&
            verified.Select(attempt => attempt.TestId).Distinct(StringComparer.Ordinal).Count() == expected / repetitions;
        return new(
            complete ? Plan.Sum(row => scores[row.Category] * row.Weight / 100) : null,
            complete ? (double)verified.Count(attempt => attempt.Outcome == BenchmarkOutcome.Passed) / expected : null,
            pairedDecode.Length == 0 ? null : pairedDecode.Sum(attempt => (double)attempt.GeneratedTokens!.Value) /
                pairedDecode.Sum(attempt => attempt.DecodeSeconds!.Value),
            verified.Length, expected, scores);
    }

    private static bool HasCredit(BenchmarkAttempt attempt) =>
        !string.IsNullOrWhiteSpace(attempt.TestId) && !string.IsNullOrWhiteSpace(attempt.Evidence) &&
        (attempt.Outcome switch
        {
            BenchmarkOutcome.Passed => attempt.VerifiedCredit == 1,
            BenchmarkOutcome.Partial => attempt.VerifiedCredit is > 0 and < 1,
            BenchmarkOutcome.Failed or BenchmarkOutcome.Timeout => attempt.VerifiedCredit == 0,
            _ => false
        });
}

internal sealed class BenchmarkHistory(string directory)
{
    private static readonly JsonSerializerOptions Format = new()
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    internal void Write(BenchmarkRun run)
    {
        Validate(run.Id, run);
        AppPaths.CheckParents(directory);
        Directory.CreateDirectory(directory);
        string target = AppPaths.Child(directory, $"{run.Id:N}.json");
        string temporary = AppPaths.Child(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, run, Format);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal BenchmarkRun Read(Guid id)
    {
        AppPaths.CheckParents(directory);
        string target = AppPaths.Child(directory, $"{id:N}.json");
        using var stream = new FileStream(target, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var run = JsonSerializer.Deserialize<BenchmarkRun>(stream, Format)
            ?? throw new InvalidDataException("The stored benchmark run is empty.");
        Validate(id, run);
        return run;
    }

    internal Guid[] List()
    {
        AppPaths.CheckParents(directory);
        if (!Directory.Exists(directory)) return [];
        return Directory.EnumerateFiles(directory, "*.json")
            .Select(path => Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "N", out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty).ToArray();
    }

    private static void Validate(Guid id, BenchmarkRun run)
    {
        if (id == Guid.Empty || run.Id != id || string.IsNullOrWhiteSpace(run.SuiteVersion) ||
            string.IsNullOrWhiteSpace(run.Model) || string.IsNullOrWhiteSpace(run.Configuration) ||
            !Enum.IsDefined(run.Depth) || !Enum.IsDefined(run.State) || run.ScoringVersion < 1 || run.Attempts is null ||
            run.Attempts.Any(attempt => attempt is null))
            throw new InvalidDataException("The benchmark run metadata is incomplete or invalid.");
    }
}
