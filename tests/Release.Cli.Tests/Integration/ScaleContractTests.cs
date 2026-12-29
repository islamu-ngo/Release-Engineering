using System.Diagnostics;
using System.Globalization;
using System.Text;
using Release.Core.Values;
using TUnit.Assertions;
using TUnit.Assertions.Extensions;
using TUnit.Core;

namespace Release.Cli.Tests.Integration;

[NotInParallel]
public sealed class ScaleContractTests
{
    [Test]
    public async Task History_PreservesEveryMessageAcrossTheFormerOutputLimit()
    {
        DirectoryInfo repository = Directory.CreateTempSubdirectory("history-");
        try
        {
            const int count = 1250;
            string payload = new('x', 7000);
            string[] messages = Enumerable.Range(1, count)
                .Select(index => $"fix(cli): revision {index:D4}\n\n{payload}\u001einterior separator").ToArray();
            StringBuilder input = new();
            foreach (string message in messages)
            {
                input.Append(CultureInfo.InvariantCulture,
                    $"commit refs/heads/main\ncommitter Fixture <fixture@example.invalid> 1700000000 +0000\ndata {Encoding.UTF8.GetByteCount(message)}\n{message}\n\n");
            }

            await GitAsync(repository, ["init", "--quiet"]);
            await GitAsync(repository, ["fast-import", "--quiet"], input.ToString());
            string[] ids = (await GitAsync(repository, ["rev-list", "main"])).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            await Assert.That(ids.Length).IsEqualTo(count);
            CountingRunner runner = new();
            Stopwatch clock = Stopwatch.StartNew();
            var history = await new GitRepositoryValidator(runner).ReadCommitRangeAsync(repository.FullName, "main");
            await RecordAsync("history", clock, runner, input.Length);
            await Assert.That(history.IsSuccess).IsTrue();
            var records = history.Value!;
            await Assert.That(records.Select(commit => commit.Oid.Value).SequenceEqual(ids)).IsTrue();
            await Assert.That(records.Select(commit => commit.RawMessage).SequenceEqual(messages.Reverse())).IsTrue();
        }
        finally
        {
            repository.Delete(recursive: true);
        }
    }

    [Test]
    public async Task Migrations_IdenticalBlobIdsAvoidRepeatedReads()
    {
        DirectoryInfo repository = Directory.CreateTempSubdirectory("migrations-");
        try
        {
            string root = Directory.CreateDirectory(Path.Combine(repository.FullName, "db", "Migrations")).FullName;
            await GitAsync(repository, ["init", "--quiet"]);
            const int count = 64;
            for (int index = count - 1; index >= 0; index--)
            {
                await File.WriteAllTextAsync(Path.Combine(root, $"2026010100{index:D4}_Change.cs"), $"migration {index:D4}");
            }

            await GitAsync(repository, ["add", "db"]);
            await GitAsync(repository, ["commit", "--quiet", "-m", "chore(build): baseline"]);
            var baseline = GitOid.Parse(await GitAsync(repository, ["rev-parse", "HEAD"])).Value;
            await File.WriteAllTextAsync(Path.Combine(root, "20260101000013_Change.cs"), "changed");
            await GitAsync(repository, ["commit", "--quiet", "-am", "fix(cli): change one migration"]);
            var head = GitOid.Parse(await GitAsync(repository, ["rev-parse", "HEAD"])).Value;
            CountingRunner runner = new();
            GitProcessObjectReader reader = new(runner);
            EfMigrationContractDiffer differ = new(reader);
            Stopwatch clock = Stopwatch.StartNew();
            var targets = await MigrationSelection.DiscoverAsync(reader, repository.FullName,
                ContractDifferConfig.Create(DifferKind.EfMigrations, [new("db/Migrations"), new("db")]).Value!,
                baseline, head, CancellationToken.None);
            await Assert.That(targets.IsSuccess).IsTrue();
            await Assert.That(targets.Value!.Count).IsEqualTo(64);
            var result = await differ.DiffAsync(new ContractDiffRequest(repository.FullName, baseline, head, false, targets.Value));
            await RecordAsync("migrations", clock, runner, count * 14);
            await Assert.That(result.IsSuccess).IsTrue();
            var finding = result.Value!.Single();
            await Assert.That(finding.Target).IsEqualTo("20260101000013_Change");
            await Assert.That(finding.Kind).IsEqualTo("migration-modified");
            await Assert.That(runner.Processes).IsLessThanOrEqualTo(4);
            CountingRunner endpoints = new();
            GitProcessObjectReader validation = new(endpoints);
            await Assert.That((await validation.RequireCommitAsync(repository.FullName, baseline, CancellationToken.None)).IsSuccess).IsTrue();
            await Assert.That((await validation.RequireCommitAsync(repository.FullName, head, CancellationToken.None)).IsSuccess).IsTrue();
            await Assert.That(endpoints.Processes).IsEqualTo(2);
        }
        finally
        {
            repository.Delete(recursive: true);
        }
    }

    [Test]
    public async Task History_PartialRecordOrProcessFailureNeverExposesAPrefix()
    {
        GitHistoryCapture capture = new();
        byte[] record = Encoding.UTF8.GetBytes("9d1588801234567890abcdef1234567890abcdef\u001ffix(cli): résumé\0");
        await Assert.That(capture.Append(record.AsSpan(0, record.Length - 2))).IsTrue();
        await Assert.That(capture.Append(record.AsSpan(record.Length - 2))).IsTrue();
        var failed = capture.Complete(OperationResult.Ok(new ProcessExecutionResult(1, "", "interrupted")));
        await Assert.That(failed.IsSuccess).IsFalse();
        await Assert.That(failed.TryGetValue(out var prefix)).IsFalse();
        await Assert.That(prefix).IsNull();
        await Assert.That(capture.Append(record.AsSpan(0, record.Length - 1))).IsTrue();
        var truncated = capture.Complete(OperationResult.Ok(new ProcessExecutionResult(0, "", "")));
        await Assert.That(truncated.IsSuccess).IsFalse();
        await Assert.That(truncated.TryGetValue(out var partialHistory)).IsFalse();
        await Assert.That(partialHistory).IsNull();
        await Assert.That(capture.Append(new byte[1024 * 1024])).IsFalse();
    }

    private static async Task<string> GitAsync(DirectoryInfo repository, string[] arguments, string? input = null)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessExecutionRequest(
            FileName: "git", Arguments: ["-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid",
                "-c", "commit.gpgSign=false", .. arguments], WorkingDirectory: repository.FullName, StandardInput: input));
        if (!result.IsSuccess || result.Value!.ExitCode != 0)
        {
            throw new InvalidDataException(result.Message ?? result.Value!.StandardError);
        }

        return result.Value.StandardOut.Trim();
    }

    private static async Task RecordAsync(string name, Stopwatch clock, CountingRunner runner, int bytes)
    {
        using Process process = Process.GetCurrentProcess();
        string report = string.Create(CultureInfo.InvariantCulture,
            $"fixture={bytes} elapsedMs={clock.ElapsedMilliseconds} testHostPeakBytes={process.PeakWorkingSet64} processes={runner.Processes} stdoutBytes={runner.Bytes}");
        await File.WriteAllTextAsync(Path.Combine(AppContext.BaseDirectory, $"scale-{name}.txt"), report);
    }

    private sealed class CountingRunner : IProcessRunner
    {
        public int Processes { get; private set; }
        public long Bytes { get; private set; }

        public async Task<OperationResult<ProcessExecutionResult>> RunAsync(
            ProcessExecutionRequest request, CancellationToken cancellationToken = default)
        {
            Processes++;
            if (request.Output is { } output)
            {
                request = request with { Output = new MeasuredOutput(this, output) };
            }

            var result = await new ProcessRunner().RunAsync(request, cancellationToken);
            if (result.IsSuccess)
            {
                Bytes += Encoding.UTF8.GetByteCount(result.Value!.StandardOut);
            }

            return result;
        }

        private sealed class MeasuredOutput(CountingRunner runner, IProcessOutput inner) : IProcessOutput
        {
            public bool Append(ReadOnlySpan<byte> bytes)
            {
                runner.Bytes += bytes.Length;
                return inner.Append(bytes);
            }
        }
    }
}
