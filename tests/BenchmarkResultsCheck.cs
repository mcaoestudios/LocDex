using System.IO;

namespace LocDex;

public partial class Shell
{
    static void CheckBenchmarkResults(string directory)
    {
        int[] counts = [20, 15, 15, 15, 10, 10, 5];
        var results = counts.SelectMany((count, category) => Enumerable.Range(1, count).Select(test =>
            new BenchmarkAttempt($"{category}-{test}", (BenchmarkCategory)category, 1,
                BenchmarkOutcome.Passed, 1, "Fixture assertion passed", 2, 60, 1))).ToArray();
        results[0] = results[0] with { Outcome = BenchmarkOutcome.Partial, VerifiedCredit = 0.5, GeneratedTokens = 30, DecodeSeconds = 2 };
        var run = new BenchmarkRun(Guid.NewGuid(), "fixture", "fixture-model", "fixture-config",
            BenchmarkDepth.Standard, DateTimeOffset.UtcNow, BenchmarkRunState.Completed, results);
        var complete = BenchmarkScoring.Summarize(run);
        if (complete.Capability != 99.375 || complete.VerifiedSuccessRate != 89d / 90 ||
            complete.DecodeTokensPerSecond != 5370d / 91 || complete.Expected != 90)
            throw new InvalidOperationException("Benchmark capability, reliability or sustained decode aggregation changed.");
        var extended = run with
        {
            Depth = BenchmarkDepth.Extended,
            Attempts = Enumerable.Range(1, 3).SelectMany(repeat => results.Select(attempt => attempt with { Repeat = repeat })).ToArray()
        };
        if (BenchmarkScoring.Summarize(extended) is not { Capability: 99.375, Expected: 270 } ||
            BenchmarkScoring.Summarize(run with { ScoringVersion = 2 }).Capability != null)
            throw new InvalidOperationException("Benchmark scoring accepted an incompatible version or discarded repeated fixtures.");

        var history = new BenchmarkHistory(Path.Combine(directory, "Benchmark results"));
        var checkpoint = run with { State = BenchmarkRunState.Running, Attempts = results[..1] };
        history.Write(checkpoint);
        var reopened = new BenchmarkHistory(Path.Combine(directory, "Benchmark results"));
        if (reopened.Read(run.Id).Attempts.Single() != results[0] ||
            BenchmarkScoring.Summarize(reopened.Read(run.Id)).Capability != null)
            throw new InvalidOperationException("Benchmark history discarded a checkpoint or ranked it as complete.");
        history.Write(run);
        if (reopened.List().Single() != run.Id || !reopened.Read(run.Id).Attempts.SequenceEqual(results))
            throw new InvalidOperationException("Benchmark history did not atomically replace the checkpoint.");

        results[1] = results[1] with { Outcome = BenchmarkOutcome.Invalid, VerifiedCredit = null };
        if (BenchmarkScoring.Summarize(run).Capability != null)
            throw new InvalidOperationException("An infrastructure failure received a capability score.");
        results[1] = results[0];
        if (BenchmarkScoring.Summarize(run).Capability != null)
            throw new InvalidOperationException("Duplicate benchmark attempts received a capability score.");

        CheckBenchmarkRunner(directory);
    }

    static void CheckBenchmarkRunner(string directory)
    {
        int[] quickCounts = [4, 3, 2, 2, 2, 1, 1];
        var fixtures = quickCounts.SelectMany((count, category) => Enumerable.Range(1, count).Select(test =>
            new BenchmarkFixture($"{category}-{test}", (BenchmarkCategory)category, true, "Return 4", TimeSpan.FromSeconds(1),
                text => text == "4" ? new(BenchmarkOutcome.Passed, 1, "Exact answer matched") :
                    new(BenchmarkOutcome.Failed, 0, "Exact answer did not match")))).ToArray();
        var history = new BenchmarkHistory(Path.Combine(directory, "Runner results"));
        var runner = new BenchmarkRunner(history);
        int calls = 0;
        var completed = runner.Run("fixture", "fixture-model", "fixture-config", BenchmarkDepth.Quick, fixtures,
            (_, _) => Task.FromResult(new BenchmarkReply(++calls == 1 ? "I passed" : "4")), CancellationToken.None)
            .GetAwaiter().GetResult();
        if (completed.State != BenchmarkRunState.Completed || calls != 15 ||
            completed.Attempts[0].Outcome != BenchmarkOutcome.Failed ||
            BenchmarkScoring.Summarize(completed).VerifiedSuccessRate != 14d / 15)
            throw new InvalidOperationException("The benchmark runner skipped independent verification of its replies.");

        using var cancellation = new CancellationTokenSource();
        calls = 0;
        var cancelled = runner.Run("fixture", "fixture-model", "fixture-config", BenchmarkDepth.Quick, fixtures,
            (_, token) =>
            {
                if (++calls == 2) cancellation.Cancel();
                token.ThrowIfCancellationRequested();
                return Task.FromResult(new BenchmarkReply("4"));
            }, cancellation.Token).GetAwaiter().GetResult();
        if (cancelled.State != BenchmarkRunState.Cancelled || calls != 2 ||
            history.Read(cancelled.Id).Attempts.Length != 1 || BenchmarkScoring.Summarize(cancelled).Capability != null)
            throw new InvalidOperationException("Benchmark cancellation lost verified progress or left the run ranked.");
    }
}
