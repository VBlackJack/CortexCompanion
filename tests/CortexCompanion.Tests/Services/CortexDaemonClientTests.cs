// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Security.Cryptography;
using System.Text;
using CortexCompanion.Interfaces;
using CortexCompanion.Models;
using CortexCompanion.Services;
using CortexCompanion.Tests.TestSupport;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class CortexDaemonClientTests
{
    [TestMethod]
    public void ComputeEnvironmentFingerprintMatchesPythonNormalizationAndEscaping()
    {
        Dictionary<string, string> environment = new(StringComparer.Ordinal)
        {
            ["PATH"] = @"C:\Windows\System32",
            ["LocalAppData"] = @"C:\Équipe\a&b+c<d>'e\🔒",
            ["cortex_MixEd"] = "v1\t\"quote\"",
        };

        string actual = CortexDaemonClient.ComputeEnvironmentFingerprint(environment);
        // Python json.dumps([["CORTEX_MIXED", "v1\\t\"quote\""], ["LOCALAPPDATA", "C:\\Équipe\\a&b+c<d>'e\\🔒"]])
        const string expectedCanonicalJson =
            "[[\"CORTEX_MIXED\", \"v1\\t\\\"quote\\\"\"], " +
            "[\"LOCALAPPDATA\", \"C:\\\\Équipe\\\\a&b+c<d>'e\\\\\\ud83d\\udd12\"]]";
        string pythonJsonAscii = expectedCanonicalJson.Replace(
            "É",
            "\\u00c9",
            StringComparison.Ordinal);
        string expected = Convert.ToHexStringLower(
            SHA256.HashData(Encoding.UTF8.GetBytes(pythonJsonAscii)));

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    public async Task SearchClientUsesDaemonResponseWithoutSpawningProcessRunner()
    {
        SearchResponse expected = new(
            1,
            "search",
            "succeeded",
            "hybrid",
            false,
            [new SearchHit("id-1", "Title", "Excerpt", "a.md", "docs", "note", "", null)]);
        StubDaemonClient daemon = new(_ => Task.FromResult<SearchResponse?>(expected));
        StubProcessRunner runner = new(ProcessRunResult.Completed(1, "", "should not run"));
        SearchClient client = new(runner, "cortex.exe", TimeSpan.FromSeconds(5), daemon);

        SearchResponse actual = await client.SearchAsync("query", "docs", "note", CancellationToken.None);

        Assert.AreSame(expected, actual);
        Assert.IsNull(runner.LastRequest);
    }

    [TestMethod]
    public async Task SearchClientFallsBackToProcessRunnerWhenDaemonReturnsNull()
    {
        const string payload = """
            {"contract_version":1,"operation":"search","status":"succeeded","mode":"vector-only",
             "degraded":false,"results":[]}
            """;
        StubDaemonClient daemon = new(_ => Task.FromResult<SearchResponse?>(null));
        StubProcessRunner runner = new(ProcessRunResult.Completed(0, payload, string.Empty));
        SearchClient client = new(runner, "cortex.exe", TimeSpan.FromSeconds(5), daemon);

        SearchResponse actual = await client.SearchAsync("query", string.Empty, string.Empty, CancellationToken.None);

        Assert.IsNotNull(runner.LastRequest);
        Assert.AreEqual("vector-only", actual.Mode);
    }

    [TestMethod]
    public async Task SearchClientPropagatesCancellationAndTimeoutWithoutFallback()
    {
        StubDaemonClient cancellingDaemon = new(ct => Task.FromException<SearchResponse?>(
            new OperationCanceledException(ct)));
        StubProcessRunner cancelRunner = new(ProcessRunResult.Completed(0, "{}", string.Empty));
        SearchClient cancelClient = new(cancelRunner, "cortex.exe", TimeSpan.FromSeconds(5), cancellingDaemon);
        using CancellationTokenSource cts = new();
        cts.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(
            () => cancelClient.SearchAsync("query", string.Empty, string.Empty, cts.Token));
        Assert.IsNull(cancelRunner.LastRequest);

        StubDaemonClient timeoutDaemon = new(_ => Task.FromException<SearchResponse?>(
            new TimeoutException()));
        StubProcessRunner timeoutRunner = new(ProcessRunResult.Completed(0, "{}", string.Empty));
        SearchClient timeoutClient = new(timeoutRunner, "cortex.exe", TimeSpan.FromSeconds(5), timeoutDaemon);

        await Assert.ThrowsAsync<TimeoutException>(
            () => timeoutClient.SearchAsync("query", string.Empty, string.Empty, CancellationToken.None));
        Assert.IsNull(timeoutRunner.LastRequest);

        StubDaemonClient errorDaemon = new(_ => Task.FromException<SearchResponse?>(
            new InvalidDataException("Search process failed.")));
        StubProcessRunner errorRunner = new(ProcessRunResult.Completed(0, "{}", string.Empty));
        SearchClient errorClient = new(errorRunner, "cortex.exe", TimeSpan.FromSeconds(5), errorDaemon);

        await Assert.ThrowsAsync<InvalidDataException>(
            () => errorClient.SearchAsync("query", string.Empty, string.Empty, CancellationToken.None));
        Assert.IsNull(errorRunner.LastRequest);
    }

    [TestMethod]
    public async Task SearchRequestSerializationIncludesAndValidatesRetrievalMode()
    {
        byte[] withMode = CortexDaemonClient.SerializeSearchRequest("q", "ops", "note", SearchClient.RetrievalModeHybrid);
        using System.Text.Json.JsonDocument docWithMode =
            System.Text.Json.JsonDocument.Parse(withMode.AsMemory(0, withMode.Length - 1));
        System.Text.Json.JsonElement paramsWithMode = docWithMode.RootElement.GetProperty("params");
        Assert.AreEqual("hybrid", paramsWithMode.GetProperty("retrieval_mode").GetString());

        byte[] withoutMode = CortexDaemonClient.SerializeSearchRequest("q", string.Empty, string.Empty, string.Empty);
        using System.Text.Json.JsonDocument docWithoutMode =
            System.Text.Json.JsonDocument.Parse(withoutMode.AsMemory(0, withoutMode.Length - 1));
        System.Text.Json.JsonElement paramsWithoutMode = docWithoutMode.RootElement.GetProperty("params");
        Assert.IsFalse(paramsWithoutMode.TryGetProperty("retrieval_mode", out System.Text.Json.JsonElement _));

        StubDaemonClient capturingDaemon = new(_ => Task.FromResult<SearchResponse?>(null));
        SearchClient searchClient = new(
            new StubProcessRunner(ProcessRunResult.Completed(0, "{\"contract_version\":1,\"operation\":\"search\",\"status\":\"succeeded\",\"mode\":\"hybrid\",\"degraded\":false,\"results\":[]}", string.Empty)),
            "cortex.exe",
            TimeSpan.FromSeconds(5),
            capturingDaemon);

        await searchClient.SearchAsync("q", string.Empty, string.Empty, SearchClient.RetrievalModeHybrid, CancellationToken.None);
        Assert.AreEqual(SearchClient.RetrievalModeHybrid, capturingDaemon.LastRetrievalMode);

        CortexDaemonClient realClient = new();
        await Assert.ThrowsAsync<ArgumentException>(
            () => realClient.TrySearchAsync("q", string.Empty, string.Empty, "invalid", TimeSpan.FromSeconds(5), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(
            () => realClient.TrySearchAsync("q", string.Empty, string.Empty, " ", TimeSpan.FromSeconds(5), CancellationToken.None));
    }

    [TestMethod]
    public async Task BoundedLineReaderReadsMultipleBufferedLinesAndEnforcesExactByteLimit()
    {
        string firstLine = "{\"status\":\"accepted\"}";
        string secondLine = new('x', 9_000);
        byte[] payload = Encoding.UTF8.GetBytes($"{firstLine}\r\n{secondLine}\n");
        using MemoryStream stream = new(payload);
        CortexDaemonClient.BoundedLineReader reader = new(stream, bufferSize: 4096);

        string readFirst = await reader.ReadLineAsync(64, CancellationToken.None);
        string readSecond = await reader.ReadLineAsync(16_384, CancellationToken.None);

        Assert.AreEqual(firstLine, readFirst);
        Assert.AreEqual(secondLine, readSecond);

        using MemoryStream exactStream = new(Encoding.UTF8.GetBytes("1234\n"));
        CortexDaemonClient.BoundedLineReader exactReader = new(exactStream);
        Assert.AreEqual("1234", await exactReader.ReadLineAsync(5, CancellationToken.None));

        using MemoryStream overStream = new(Encoding.UTF8.GetBytes("12345\n"));
        CortexDaemonClient.BoundedLineReader overReader = new(overStream);
        await Assert.ThrowsAsync<InvalidDataException>(
            () => overReader.ReadLineAsync(5, CancellationToken.None));
    }

    private sealed class StubDaemonClient(Func<CancellationToken, Task<SearchResponse?>> search)
        : ICortexDaemonClient
    {
        public string? LastRetrievalMode { get; private set; }

        public Task<SearchResponse?> TrySearchAsync(
            string query,
            string section,
            string sourceKind,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            TrySearchAsync(query, section, sourceKind, SearchClient.RetrievalModeAuto, timeout, cancellationToken);

        public Task<SearchResponse?> TrySearchAsync(
            string query,
            string section,
            string sourceKind,
            string retrievalMode,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            LastRetrievalMode = retrievalMode;
            return search(cancellationToken);
        }

        public Task<DaemonStatusSnapshot?> TryGetStatusAsync(
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<DaemonStatusSnapshot?>(null);
    }
}
