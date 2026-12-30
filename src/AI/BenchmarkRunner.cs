using System.Diagnostics;
using System.IO;
using System.Net.Http;

namespace LocDex;

internal sealed record BenchmarkFixture(string Id, BenchmarkCategory Category, bool IncludeInQuick,
    string Prompt, TimeSpan Timeout, Func<string, BenchmarkVerdict> Verify);

internal sealed record BenchmarkVerdict(BenchmarkOutcome Outcome, double? Credit, string Evidence);
internal sealed record BenchmarkReply(string Text, int? GeneratedTokens = null, double? DecodeSeconds = null);

internal sealed class BenchmarkRunner(BenchmarkHistory history)
{
    private static readonly SemaphoreSlim ActiveRun = new(1, 1);

    internal async Task<BenchmarkRun> Run(string suiteVersion, string model, string configuration,
        BenchmarkDepth depth, IReadOnlyList<BenchmarkFixture> fixtures,
        Func<string, CancellationToken, Task<BenchmarkReply>> execute,
        CancellationToken cancellation, Action<BenchmarkRun>? progress = null)
    {
        var selected = fixtures.Where(fixture => depth != BenchmarkDepth.Quick || fixture.IncludeInQuick).ToArray();
        if (!Enum.IsDefined(depth) || !BenchmarkScoring.MatchesSuite(depth, selected.Select(fixture => fixture.Category)) ||
            selected.Select(fixture => fixture.Id).Distinct(StringComparer.Ordinal).Count() != selected.Length ||
            selected.Any(fixture => string.IsNullOrWhiteSpace(fixture.Id) || string.IsNullOrWhiteSpace(fixture.Prompt) ||
                fixture.Timeout <= TimeSpan.Zero || fixture.Timeout > TimeSpan.FromHours(1)))
            throw new InvalidDataException("The selected benchmark suite is incomplete or invalid.");

        if (!await ActiveRun.WaitAsync(0, cancellation))
            throw new InvalidOperationException("A benchmark is already running.");

        var started = new BenchmarkRun(Guid.NewGuid(), suiteVersion, model, configuration, depth,
            DateTimeOffset.UtcNow, BenchmarkRunState.Running, []);
        var attempts = new List<BenchmarkAttempt>();
        BenchmarkRun Save(BenchmarkRunState state)
        {
            var snapshot = started with { State = state, Attempts = attempts.ToArray() };
            history.Write(snapshot);
            progress?.Invoke(snapshot);
            return snapshot;
        }

        try
        {
            Save(BenchmarkRunState.Running);
            int repetitions = depth == BenchmarkDepth.Extended ? 3 : 1;
            for (int repeat = 1; repeat <= repetitions; repeat++)
            {
                foreach (var fixture in selected)
                {
                    if (cancellation.IsCancellationRequested) return Save(BenchmarkRunState.Cancelled);
                    try
                    {
                        attempts.Add(await Attempt(fixture, repeat, execute, cancellation));
                    }
                    catch (Exception exception) when (cancellation.IsCancellationRequested &&
                        exception is OperationCanceledException or IOException or HttpRequestException)
                    {
                        return Save(BenchmarkRunState.Cancelled);
                    }
                    catch
                    {
                        Save(BenchmarkRunState.Failed);
                        throw;
                    }
                    Save(BenchmarkRunState.Running);
                }
            }
            return Save(cancellation.IsCancellationRequested ? BenchmarkRunState.Cancelled : BenchmarkRunState.Completed);
        }
        finally
        {
            ActiveRun.Release();
        }
    }

    private static async Task<BenchmarkAttempt> Attempt(BenchmarkFixture fixture, int repeat,
        Func<string, CancellationToken, Task<BenchmarkReply>> execute, CancellationToken cancellation)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        deadline.CancelAfter(fixture.Timeout);
        var watch = Stopwatch.StartNew();
        BenchmarkReply? reply = null;
        BenchmarkVerdict verdict;
        try
        {
            reply = await execute(fixture.Prompt, deadline.Token);
            deadline.Token.ThrowIfCancellationRequested();
            verdict = fixture.Verify(reply.Text);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !cancellation.IsCancellationRequested)
        {
            verdict = new(BenchmarkOutcome.Timeout, 0, "The fixture deadline expired before verification.");
        }
        catch (Exception exception) when (!cancellation.IsCancellationRequested && exception is IOException or HttpRequestException)
        {
            verdict = new(BenchmarkOutcome.Invalid, null, $"Fixture execution failed ({exception.GetType().Name}).");
        }
        return new(fixture.Id, fixture.Category, repeat, verdict.Outcome, verdict.Credit, verdict.Evidence,
            watch.Elapsed.TotalSeconds, reply?.GeneratedTokens, reply?.DecodeSeconds);
    }
}
