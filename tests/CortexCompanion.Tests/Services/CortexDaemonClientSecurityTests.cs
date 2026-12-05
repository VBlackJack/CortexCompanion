// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;
using CortexCompanion.Constants;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.Tests.Services;

[TestClass]
public sealed class CortexDaemonClientSecurityTests
{
    private const string Fingerprint = "abc123";
    private static readonly CliVersion Floor = new(2026, 1, 1, 1);
    private static readonly TimeSpan PipeTimeout = TimeSpan.FromSeconds(10);

    [TestMethod]
    public void AcceptedReplyIsValidatedAndExposesVersionAndPid()
    {
        CortexDaemonClient client = new(Floor);

        bool valid = client.TryValidateOpeningReply(
            Parse(Reply()),
            Fingerprint,
            out string version,
            out int pid);

        Assert.IsTrue(valid);
        Assert.AreEqual("2026.0101.02", version);
        Assert.AreEqual(4242, pid);
    }

    [TestMethod]
    public void RejectedStatusIsRefused() => AssertRefused(Reply(status: "rejected"));

    [TestMethod]
    public void UnknownStatusIsRefused() => AssertRefused(Reply(status: "maybe"));

    [TestMethod]
    public void FingerprintMismatchIsRefused() => AssertRefused(Reply(environment: "other-fingerprint"));

    [TestMethod]
    public void VersionBelowTheFloorIsRefused() => AssertRefused(Reply(version: "2025.1231.01"));

    [TestMethod]
    public void UnparseableVersionIsRefused() => AssertRefused(Reply(version: "not-a-version"));

    [TestMethod]
    public void ProtocolMismatchIsRefused() =>
        AssertRefused(Reply(protocol: AppConstants.DaemonProtocolVersion + 1));

    [TestMethod]
    [DataRow(0)]
    [DataRow(-1)]
    public void NonPositivePidIsRefused(int pid) => AssertRefused(Reply(pid: pid));

    [TestMethod]
    [DataRow("[]")]
    [DataRow("\"text\"")]
    [DataRow("{}")]
    [DataRow("{\"protocol\":1,\"status\":\"accepted\"}")]
    [DataRow("{\"protocol\":1,\"status\":1,\"environment\":\"abc123\"}")]
    public void MalformedOrIncompleteReplyIsRefused(string json) => AssertRefused(json);

    [TestMethod]
    public async Task PeerOwnedByTheExpectedUserIsAccepted()
    {
        SecurityIdentifier self = WindowsIdentity.GetCurrent().User!;

        bool verified = await VerifyAgainstLocalServerAsync(self);

        Assert.IsTrue(verified);
    }

    [TestMethod]
    public async Task PeerOwnedByAForeignUserIsRefused()
    {
        SecurityIdentifier foreign = new("S-1-5-21-1-2-3-1999");

        bool verified = await VerifyAgainstLocalServerAsync(foreign);

        Assert.IsFalse(verified);
    }

    private static void AssertRefused(string json)
    {
        CortexDaemonClient client = new(Floor);

        bool valid = client.TryValidateOpeningReply(Parse(json), Fingerprint, out string version, out int pid);

        Assert.IsFalse(valid);
        Assert.AreEqual(string.Empty, version);
        Assert.IsLessThanOrEqualTo(0, pid);
    }

    private static JsonElement Parse(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    private static string Reply(
        string status = "accepted",
        string environment = Fingerprint,
        string version = "2026.0101.02",
        int pid = 4242,
        int protocol = AppConstants.DaemonProtocolVersion) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["protocol"] = protocol,
            ["status"] = status,
            ["environment"] = environment,
            ["product_version"] = version,
            ["pid"] = pid,
        });

    private static async Task<bool> VerifyAgainstLocalServerAsync(SecurityIdentifier expected)
    {
        string pipeName = "CortexCompanion.Tests." + Guid.NewGuid().ToString("N");
        using CancellationTokenSource timeout = new(PipeTimeout);
        await using NamedPipeServerStream server = new(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous);
        Task accept = server.WaitForConnectionAsync(timeout.Token);
        await using NamedPipeClientStream client = new(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeout.Token);
        await accept;

        return CortexDaemonClient.VerifyServerPeerSid(client, expected);
    }
}
