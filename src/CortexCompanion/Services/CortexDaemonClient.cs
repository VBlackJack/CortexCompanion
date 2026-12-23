// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CortexCompanion.Constants;
using CortexCompanion.Interfaces;
using CortexCompanion.Logging;
using CortexCompanion.Models;
using Microsoft.Win32.SafeHandles;

namespace CortexCompanion.Services;

/// <summary>
/// Connects per request to the shared per-user Cortex daemon named pipe with SID verification,
/// session-token authentication, and exact environment-fingerprint matching.
/// </summary>
public sealed partial class CortexDaemonClient : ICortexDaemonClient
{
    private const string DesktopFrameKind = "desktop";
    private const string StatusFrameKind = "status";
    private const string AcceptedStatus = "accepted";
    private const string RejectedStatus = "rejected";
    private const string JsonRpcVersion = "2.0";
    private const string DesktopSearchMethod = "desktop/search";
    private const string CancelledNotificationMethod = "notifications/cancelled";
    private const string EnvironmentFingerprintPrefix = "CORTEX_";
    private const int SearchRequestId = 1;
    private const int JsonRpcMethodNotFoundCode = -32601;
    private const int JsonRpcInvalidParamsCode = -32602;
    private const int JsonRpcServerErrorCode = -32000;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x0008;

    private static readonly string[] FingerprintEnvironmentKeys =
    [
        "APPDATA",
        "LOCALAPPDATA",
        "XDG_DATA_HOME",
    ];

    private static readonly Regex EndpointSuffixPattern = EndpointSuffixRegex();
    private static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    private readonly CliVersion _minimumDaemonVersion;
    private readonly IReadOnlyDictionary<string, string>? _environmentOverride;
    private readonly Func<string?>? _expectedConfiguration;

    /// <summary>Initializes a daemon client enforcing the compatible daemon product floor.</summary>
    public CortexDaemonClient(
        CliVersion? minimumDaemonVersion = null,
        IReadOnlyDictionary<string, string>? environmentOverride = null,
        Func<string?>? expectedConfiguration = null)
    {
        if (minimumDaemonVersion is CliVersion explicitFloor)
        {
            _minimumDaemonVersion = explicitFloor;
        }
        else if (!new CliVersionPolicy().TryParse(
            AppConstants.MinSupportedCliVersion,
            out _minimumDaemonVersion))
        {
            throw new InvalidOperationException("The minimum CLI version constant is invalid.");
        }

        _environmentOverride = environmentOverride;
        _expectedConfiguration = expectedConfiguration;
    }

    /// <inheritdoc />
    public Task<SearchResponse?> TrySearchAsync(
        string query,
        string section,
        string sourceKind,
        TimeSpan timeout,
        CancellationToken cancellationToken = default) =>
        TrySearchAsync(
            query,
            section,
            sourceKind,
            SearchClient.RetrievalModeAuto,
            timeout,
            cancellationToken);

    /// <inheritdoc />
    public async Task<SearchResponse?> TrySearchAsync(
        string query,
        string section,
        string sourceKind,
        string retrievalMode,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        SearchClient.ValidateRetrievalMode(retrievalMode);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        // Read before the first wait: the status reading belongs to the caller's thread.
        string? expectedConfiguration = _expectedConfiguration?.Invoke();
        IReadOnlyDictionary<string, string> environment = ResolveEnvironment();
        string? token = TryReadDaemonToken(environment);
        if (token is null)
        {
            return null;
        }

        string expectedFingerprint = ComputeEnvironmentFingerprint(environment);
        string pipeName;
        SecurityIdentifier userSid;
        try
        {
            (pipeName, userSid) = ResolveEndpointIdentity(environment);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (SecurityException)
        {
            return null;
        }

        await using NamedPipeClientStream pipe = CreatePipeClient(pipeName);
        BoundedLineReader reader = new(pipe);
        if (!await TryConnectAndOpenAsync(
            pipe,
            reader,
            userSid,
            DesktopFrameKind,
            token,
            expectedFingerprint,
            expectedConfiguration,
            cancellationToken))
        {
            return null;
        }

        byte[] requestBytes = SerializeSearchRequest(query, section, sourceKind, retrievalMode);
        try
        {
            await pipe.WriteAsync(requestBytes, cancellationToken);
            await pipe.FlushAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return null;
        }

        using CancellationTokenSource readCts =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readCts.CancelAfter(timeout);

        string responseLine;
        try
        {
            responseLine = await reader.ReadLineAsync(
                AppConstants.DaemonMessageMaxBytes,
                readCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            await TrySendCancelNoticeAsync(pipe);
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            await TrySendCancelNoticeAsync(pipe);
            throw new TimeoutException("Daemon search exceeded the configured timeout.");
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is EndOfStreamException or IOException)
        {
            FileLogger.Warn($"Daemon pipe search interrupted; falling back ({exception.GetType().Name}).");
            return null;
        }

        return ParseSearchRpcResponse(responseLine);
    }

    /// <inheritdoc />
    public async Task<DaemonStatusSnapshot?> TryGetStatusAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();

        string? expectedConfiguration = _expectedConfiguration?.Invoke();
        IReadOnlyDictionary<string, string> environment = ResolveEnvironment();
        string? token = TryReadDaemonToken(environment);
        if (token is null)
        {
            return null;
        }

        string expectedFingerprint = ComputeEnvironmentFingerprint(environment);
        string pipeName;
        SecurityIdentifier userSid;
        try
        {
            (pipeName, userSid) = ResolveEndpointIdentity(environment);
        }
        catch (ArgumentException)
        {
            return null;
        }
        catch (SecurityException)
        {
            return null;
        }

        await using NamedPipeClientStream pipe = CreatePipeClient(pipeName);
        if (!await TryConnectAsync(pipe, cancellationToken))
        {
            return null;
        }

        if (!VerifyServerPeerSid(pipe, userSid))
        {
            return null;
        }

        string? replyLine = await ExchangeOpeningFrameLineAsync(
            pipe,
            new BoundedLineReader(pipe),
            StatusFrameKind,
            token,
            expectedFingerprint,
            timeout,
            cancellationToken);
        if (replyLine is null)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(replyLine);
            JsonElement root = document.RootElement;
            if (!TryValidateOpeningReply(
                root,
                expectedFingerprint,
                out string? version,
                out int pid,
                expectedConfiguration))
            {
                return null;
            }

            if (!root.TryGetProperty("daemon", out JsonElement daemon) ||
                daemon.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            int sessions = daemon.TryGetProperty("sessions", out JsonElement sessionsProp) &&
                sessionsProp.TryGetInt32(out int parsedSessions)
                ? parsedSessions
                : 0;
            bool draining = daemon.TryGetProperty("draining", out JsonElement drainingProp) &&
                drainingProp.ValueKind == JsonValueKind.True;

            return new DaemonStatusSnapshot(
                AppConstants.DaemonProtocolVersion,
                version,
                Text(root, "environment") ?? expectedFingerprint,
                pid,
                sessions,
                draining);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal async Task<DaemonOpeningProbeResult> ProbeOpeningAsync(
        string kind,
        string? tokenOverride,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);

        IReadOnlyDictionary<string, string> environment = ResolveEnvironment();
        string? token = tokenOverride ?? TryReadDaemonToken(environment);
        if (string.IsNullOrEmpty(token))
        {
            return new DaemonOpeningProbeResult(false, false, "missing_token", null, null, null);
        }

        string expectedFingerprint = ComputeEnvironmentFingerprint(environment);
        (string pipeName, SecurityIdentifier userSid) = ResolveEndpointIdentity(environment);
        await using NamedPipeClientStream pipe = CreatePipeClient(pipeName);
        string? connectFailure = await TryConnectWithDiagnosticAsync(pipe, cancellationToken);
        if (connectFailure is not null)
        {
            return new DaemonOpeningProbeResult(false, false, connectFailure, null, null, null);
        }

        if (!VerifyServerPeerSid(pipe, userSid))
        {
            return new DaemonOpeningProbeResult(true, false, "foreign_peer", null, null, null);
        }

        string? replyLine = await ExchangeOpeningFrameLineAsync(
            pipe,
            new BoundedLineReader(pipe),
            kind,
            token,
            expectedFingerprint,
            timeout,
            cancellationToken);
        if (replyLine is null)
        {
            return new DaemonOpeningProbeResult(true, false, null, null, null, null);
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(replyLine);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("protocol", out JsonElement protocolProp) ||
                !protocolProp.TryGetInt32(out int protocol) ||
                protocol != AppConstants.DaemonProtocolVersion)
            {
                return new DaemonOpeningProbeResult(true, false, "unsupported_protocol", null, null, null);
            }

            string? status = root.TryGetProperty("status", out JsonElement statusProp) &&
                statusProp.ValueKind == JsonValueKind.String
                ? statusProp.GetString()
                : null;
            string? reason = root.TryGetProperty("reason", out JsonElement reasonProp) &&
                reasonProp.ValueKind == JsonValueKind.String
                ? reasonProp.GetString()
                : null;
            string? version = root.TryGetProperty("product_version", out JsonElement versionProp) &&
                versionProp.ValueKind == JsonValueKind.String
                ? versionProp.GetString()
                : null;
            string? env = root.TryGetProperty("environment", out JsonElement envProp) &&
                envProp.ValueKind == JsonValueKind.String
                ? envProp.GetString()
                : null;
            int? pid = root.TryGetProperty("pid", out JsonElement pidProp) &&
                pidProp.TryGetInt32(out int parsedPid)
                ? parsedPid
                : null;

            return new DaemonOpeningProbeResult(
                true,
                string.Equals(status, AcceptedStatus, StringComparison.Ordinal),
                reason,
                version,
                env,
                pid);
        }
        catch (JsonException)
        {
            return new DaemonOpeningProbeResult(true, false, "malformed_frame", null, null, null);
        }
    }

    internal static string ComputeEnvironmentFingerprint(IReadOnlyDictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        Dictionary<string, string> normalized = new(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> entry in environment)
        {
            string upperKey = entry.Key.ToUpperInvariant();
            if (upperKey.StartsWith(EnvironmentFingerprintPrefix, StringComparison.Ordinal) ||
                Array.IndexOf(FingerprintEnvironmentKeys, upperKey) >= 0)
            {
                normalized[upperKey] = entry.Value;
            }
        }

        List<KeyValuePair<string, string>> sorted = normalized.ToList();
        sorted.Sort(static (left, right) =>
        {
            int keyOrder = string.CompareOrdinal(left.Key, right.Key);
            return keyOrder != 0 ? keyOrder : string.CompareOrdinal(left.Value, right.Value);
        });

        StringBuilder builder = new("[");
        for (int index = 0; index < sorted.Count; index++)
        {
            if (index > 0)
            {
                builder.Append(", ");
            }

            builder.Append('[');
            AppendPythonAsciiJsonString(builder, sorted[index].Key);
            builder.Append(", ");
            AppendPythonAsciiJsonString(builder, sorted[index].Value);
            builder.Append(']');
        }

        builder.Append(']');
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(hash);
    }

    private static void AppendPythonAsciiJsonString(StringBuilder builder, string value)
    {
        builder.Append('"');
        foreach (char character in value)
        {
            switch (character)
            {
                case '"':
                    builder.Append("\\\"");
                    break;
                case '\\':
                    builder.Append("\\\\");
                    break;
                case '\b':
                    builder.Append("\\b");
                    break;
                case '\f':
                    builder.Append("\\f");
                    break;
                case '\n':
                    builder.Append("\\n");
                    break;
                case '\r':
                    builder.Append("\\r");
                    break;
                case '\t':
                    builder.Append("\\t");
                    break;
                default:
                    if (character < 0x20 || character >= 0x7f)
                    {
                        builder.Append("\\u");
                        builder.Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                    }
                    else
                    {
                        builder.Append(character);
                    }

                    break;
            }
        }

        builder.Append('"');
    }

    private IReadOnlyDictionary<string, string> ResolveEnvironment()
    {
        if (_environmentOverride is not null)
        {
            return _environmentOverride;
        }

        Dictionary<string, string> result = new(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in Environment.GetEnvironmentVariables())
        {
            if (entry.Key is string key && entry.Value is string value)
            {
                result[key.ToUpperInvariant()] = value;
            }
        }

        return result;
    }

    private static string? TryReadDaemonToken(IReadOnlyDictionary<string, string> environment)
    {
        string? localDataHome = ResolveLocalDataHome(environment);
        if (string.IsNullOrWhiteSpace(localDataHome))
        {
            return null;
        }

        string tokenPath = Path.Combine(
            localDataHome,
            AppConstants.DaemonDirectoryName,
            AppConstants.DaemonTokenFileName);
        try
        {
            using FileStream stream = new(
                tokenPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length <= 0 || stream.Length > AppConstants.DaemonOpeningFrameMaxBytes)
            {
                return null;
            }

            byte[] buffer = new byte[stream.Length];
            int totalRead = 0;
            while (totalRead < buffer.Length)
            {
                int read = stream.Read(buffer, totalRead, buffer.Length - totalRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            string token = Encoding.ASCII.GetString(buffer, 0, totalRead).Trim();
            return string.IsNullOrEmpty(token) ? null : token;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? ResolveLocalDataHome(IReadOnlyDictionary<string, string> environment)
    {
        if (environment.TryGetValue("LOCALAPPDATA", out string? localAppData) &&
            !string.IsNullOrWhiteSpace(localAppData))
        {
            return Path.Combine(localAppData.Trim(), AppConstants.CortexInstallDirectoryName);
        }

        if (environment.TryGetValue("USERPROFILE", out string? userProfile) &&
            !string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(
                userProfile.Trim(),
                "AppData",
                "Local",
                AppConstants.CortexInstallDirectoryName);
        }

        string fallback = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return string.IsNullOrWhiteSpace(fallback)
            ? null
            : Path.Combine(fallback, AppConstants.CortexInstallDirectoryName);
    }

    private static (string PipeName, SecurityIdentifier UserSid) ResolveEndpointIdentity(
        IReadOnlyDictionary<string, string> environment)
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        SecurityIdentifier userSid = identity.User
            ?? throw new SecurityException("Current Windows user SID is unavailable.");
        string suffix = string.Empty;
        if (environment.TryGetValue(
            AppConstants.DaemonEndpointSuffixEnvironmentVariable,
            out string? rawSuffix) &&
            !string.IsNullOrWhiteSpace(rawSuffix))
        {
            string trimmed = rawSuffix.Trim();
            if (!EndpointSuffixPattern.IsMatch(trimmed))
            {
                throw new ArgumentException("Invalid daemon endpoint suffix.");
            }

            suffix = "-" + trimmed;
        }

        string pipeName = $"cortex-{userSid.Value}-v{AppConstants.DaemonProtocolVersion}{suffix}";
        return (pipeName, userSid);
    }

    private static NamedPipeClientStream CreatePipeClient(string pipeName) =>
        new(
            ".",
            pipeName,
            PipeDirection.InOut,
            PipeOptions.Asynchronous,
            TokenImpersonationLevel.Anonymous);

    private static async Task<string?> TryConnectWithDiagnosticAsync(
        NamedPipeClientStream pipe,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource connectCts =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        connectCts.CancelAfter(AppConstants.DaemonConnectTimeout);
        try
        {
            await pipe.ConnectAsync((int)AppConstants.DaemonConnectTimeout.TotalMilliseconds, connectCts.Token);
            return null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return "connect_canceled_timeout";
        }
        catch (Exception exception) when (
            exception is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return $"{exception.GetType().Name}:{exception.Message}";
        }
    }

    private static async Task<bool> TryConnectAsync(
        NamedPipeClientStream pipe,
        CancellationToken cancellationToken) =>
        await TryConnectWithDiagnosticAsync(pipe, cancellationToken) is null;

    private async Task<bool> TryConnectAndOpenAsync(
        NamedPipeClientStream pipe,
        BoundedLineReader reader,
        SecurityIdentifier expectedUserSid,
        string kind,
        string token,
        string expectedFingerprint,
        string? expectedConfiguration,
        CancellationToken cancellationToken)
    {
        if (!await TryConnectAsync(pipe, cancellationToken))
        {
            return false;
        }

        if (!VerifyServerPeerSid(pipe, expectedUserSid))
        {
            FileLogger.Warn("Refused daemon pipe held by another user.");
            return false;
        }

        string? replyLine = await ExchangeOpeningFrameLineAsync(
            pipe,
            reader,
            kind,
            token,
            expectedFingerprint,
            AppConstants.DaemonHandshakeTimeout,
            cancellationToken);
        if (replyLine is null)
        {
            return false;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(replyLine);
            JsonElement root = document.RootElement;
            // A service still loading would make the search wait: the command answers instead.
            return TryValidateOpeningReply(
                    root,
                    expectedFingerprint,
                    out string? _,
                    out int _,
                    expectedConfiguration) &&
                root.TryGetProperty("ready", out JsonElement ready) &&
                ready.ValueKind == JsonValueKind.True;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static async Task<string?> ExchangeOpeningFrameLineAsync(
        Stream pipe,
        BoundedLineReader reader,
        string kind,
        string token,
        string expectedFingerprint,
        TimeSpan handshakeTimeout,
        CancellationToken cancellationToken)
    {
        Dictionary<string, object?> openingFrame = new(StringComparer.Ordinal)
        {
            ["protocol"] = AppConstants.DaemonProtocolVersion,
            ["product_version"] = typeof(CortexDaemonClient).Assembly.GetName().Version?.ToString() ?? "0",
            ["kind"] = kind,
            ["token"] = token,
            ["environment"] = expectedFingerprint,
        };
        byte[] openingJson = JsonSerializer.SerializeToUtf8Bytes(openingFrame);
        byte[] openingBytes = new byte[openingJson.Length + 1];
        Buffer.BlockCopy(openingJson, 0, openingBytes, 0, openingJson.Length);
        openingBytes[^1] = (byte)'\n';
        if (openingBytes.Length > AppConstants.DaemonOpeningFrameMaxBytes)
        {
            return null;
        }

        using CancellationTokenSource handshakeCts =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        handshakeCts.CancelAfter(handshakeTimeout);
        try
        {
            await pipe.WriteAsync(openingBytes, handshakeCts.Token);
            await pipe.FlushAsync(handshakeCts.Token);
            return await reader.ReadLineAsync(
                AppConstants.DaemonOpeningFrameMaxBytes,
                handshakeCts.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception exception) when (
            exception is IOException or EndOfStreamException or InvalidDataException)
        {
            return null;
        }
    }

    internal bool TryValidateOpeningReply(
        JsonElement root,
        string expectedFingerprint,
        out string productVersion,
        out int pid,
        string? expectedConfiguration = null)
    {
        productVersion = string.Empty;
        pid = 0;
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (!root.TryGetProperty("protocol", out JsonElement protocolProp) ||
            !protocolProp.TryGetInt32(out int protocol) ||
            protocol != AppConstants.DaemonProtocolVersion)
        {
            return false;
        }

        if (!root.TryGetProperty("status", out JsonElement statusProp) ||
            statusProp.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? status = statusProp.GetString();
        if (string.Equals(status, RejectedStatus, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.Equals(status, AcceptedStatus, StringComparison.Ordinal))
        {
            return false;
        }

        // Either the same environment, or the same settings. Two missing values are never equal.
        bool sameEnvironment = string.Equals(Text(root, "environment"), expectedFingerprint, StringComparison.Ordinal);
        bool sameConfiguration = !string.IsNullOrEmpty(expectedConfiguration) &&
            string.Equals(Text(root, "configuration"), expectedConfiguration, StringComparison.Ordinal);
        if (!sameEnvironment && !sameConfiguration)
        {
            return false;
        }

        if (!root.TryGetProperty("product_version", out JsonElement versionProp) ||
            versionProp.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        string? parsedVersionText = versionProp.GetString();
        if (parsedVersionText is null ||
            !new CliVersionPolicy().TryParse(parsedVersionText, out CliVersion daemonVersion) ||
            !CliVersionPolicy.IsSupported(daemonVersion, _minimumDaemonVersion))
        {
            return false;
        }

        if (!root.TryGetProperty("pid", out JsonElement pidProp) ||
            !pidProp.TryGetInt32(out pid) ||
            pid <= 0)
        {
            return false;
        }

        productVersion = parsedVersionText;
        return true;
    }

    private static string? Text(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static byte[] SerializeSearchRequest(
        string query,
        string section,
        string sourceKind,
        string retrievalMode)
    {
        Dictionary<string, object?> parameters = new(StringComparer.Ordinal)
        {
            ["query"] = query,
        };
        if (!string.IsNullOrWhiteSpace(section))
        {
            parameters["section"] = section.Trim();
        }

        if (!string.IsNullOrEmpty(sourceKind))
        {
            parameters["source_kind"] = sourceKind;
        }

        if (!string.IsNullOrEmpty(retrievalMode))
        {
            parameters["retrieval_mode"] = retrievalMode;
        }

        Dictionary<string, object?> request = new(StringComparer.Ordinal)
        {
            ["jsonrpc"] = JsonRpcVersion,
            ["id"] = SearchRequestId,
            ["method"] = DesktopSearchMethod,
            ["params"] = parameters,
        };
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(request);
        byte[] line = new byte[json.Length + 1];
        Buffer.BlockCopy(json, 0, line, 0, json.Length);
        line[^1] = (byte)'\n';
        return line;
    }

    private static async Task TrySendCancelNoticeAsync(Stream pipe)
    {
        Dictionary<string, object?> notice = new(StringComparer.Ordinal)
        {
            ["jsonrpc"] = JsonRpcVersion,
            ["method"] = CancelledNotificationMethod,
            ["params"] = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                ["requestId"] = SearchRequestId,
            },
        };
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(notice);
        byte[] line = new byte[json.Length + 1];
        Buffer.BlockCopy(json, 0, line, 0, json.Length);
        line[^1] = (byte)'\n';

        using CancellationTokenSource grace = new(AppConstants.DaemonCancelGraceTimeout);
        try
        {
            await pipe.WriteAsync(line, grace.Token);
            await pipe.FlushAsync(grace.Token);
        }
        catch (Exception exception) when (
            exception is OperationCanceledException or IOException or ObjectDisposedException)
        {
            // Best-effort cancellation notice; disposing the pipe tears down the session.
        }
    }

    internal sealed class BoundedLineReader(Stream stream, int bufferSize = 4096)
    {
        private readonly Stream _stream = stream;
        private readonly byte[] _chunk = new byte[bufferSize];
        private int _offset;
        private int _count;

        public async Task<string> ReadLineAsync(int maxBytes, CancellationToken cancellationToken)
        {
            using MemoryStream buffer = new();
            while (true)
            {
                if (_offset == _count)
                {
                    _offset = 0;
                    _count = await _stream.ReadAsync(_chunk.AsMemory(0, _chunk.Length), cancellationToken);
                    if (_count == 0)
                    {
                        throw new EndOfStreamException("Daemon closed the connection before terminating a line.");
                    }
                }

                int available = _count - _offset;
                int newlineIndex = Array.IndexOf(_chunk, (byte)'\n', _offset, available);
                if (newlineIndex >= 0)
                {
                    int segmentLength = newlineIndex - _offset;
                    if (buffer.Length + segmentLength >= maxBytes)
                    {
                        throw new InvalidDataException("Daemon line exceeded the protocol size bound.");
                    }

                    if (segmentLength > 0)
                    {
                        buffer.Write(_chunk, _offset, segmentLength);
                    }

                    _offset = newlineIndex + 1;
                    break;
                }

                if (buffer.Length + available >= maxBytes)
                {
                    throw new InvalidDataException("Daemon line exceeded the protocol size bound.");
                }

                buffer.Write(_chunk, _offset, available);
                _offset = _count;
            }

            byte[] raw = buffer.ToArray();
            int length = raw.Length;
            if (length > 0 && raw[length - 1] == (byte)'\r')
            {
                length--;
            }

            try
            {
                return StrictUtf8.GetString(raw, 0, length);
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException("Daemon returned invalid UTF-8 bytes.", exception);
            }
        }
    }

    private static SearchResponse? ParseSearchRpcResponse(string responseLine)
    {
        using JsonDocument document = JsonDocument.Parse(responseLine);
        JsonElement root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("jsonrpc", out JsonElement rpcProp) ||
            rpcProp.ValueKind != JsonValueKind.String ||
            !string.Equals(rpcProp.GetString(), JsonRpcVersion, StringComparison.Ordinal) ||
            !root.TryGetProperty("id", out JsonElement idProp) ||
            !idProp.TryGetInt32(out int responseId) ||
            responseId != SearchRequestId)
        {
            throw new InvalidDataException("Daemon returned an invalid JSON-RPC search envelope.");
        }

        if (root.TryGetProperty("error", out JsonElement errorProp))
        {
            if (errorProp.ValueKind != JsonValueKind.Object ||
                !errorProp.TryGetProperty("code", out JsonElement codeProp) ||
                !codeProp.TryGetInt32(out int code))
            {
                throw new InvalidDataException("Daemon returned a malformed JSON-RPC error.");
            }

            if (code == JsonRpcMethodNotFoundCode)
            {
                return null;
            }

            if (code is JsonRpcServerErrorCode or JsonRpcInvalidParamsCode)
            {
                throw new InvalidDataException("Search process failed.");
            }

            return null;
        }

        if (!root.TryGetProperty("result", out JsonElement resultProp))
        {
            throw new InvalidDataException("Daemon omitted the search result object.");
        }

        SearchResponse? parsed = JsonSerializer.Deserialize<SearchResponse>(resultProp.GetRawText());
        return SearchClient.ValidateResponse(parsed);
    }

    internal static bool VerifyServerPeerSid(
        NamedPipeClientStream pipe,
        SecurityIdentifier expectedUserSid)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out uint serverPid) || serverPid == 0)
        {
            return false;
        }

        using SafeProcessHandle processHandle = OpenProcess(ProcessQueryLimitedInformation, false, serverPid);
        if (processHandle.IsInvalid)
        {
            return false;
        }

        if (!OpenProcessToken(processHandle, TokenQuery, out SafeAccessTokenHandle tokenHandle))
        {
            return false;
        }

        using (tokenHandle)
        {
            bool addedRef = false;
            try
            {
                tokenHandle.DangerousAddRef(ref addedRef);
                using WindowsIdentity identity = new(tokenHandle.DangerousGetHandle());
                SecurityIdentifier? serverSid = identity.User;
                return serverSid is not null && serverSid.Equals(expectedUserSid);
            }
            catch (SecurityException)
            {
                return false;
            }
            finally
            {
                if (addedRef)
                {
                    tokenHandle.DangerousRelease();
                }
            }
        }
    }

    [GeneratedRegex("^[A-Za-z0-9_]{1,32}$", RegexOptions.CultureInvariant)]
    private static partial Regex EndpointSuffixRegex();

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(
        SafePipeHandle pipe,
        out uint serverProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial SafeProcessHandle OpenProcess(
        uint desiredAccess,
        [MarshalAs(UnmanagedType.Bool)] bool inheritHandle,
        uint processId);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(
        SafeProcessHandle processHandle,
        uint desiredAccess,
        out SafeAccessTokenHandle tokenHandle);
}
