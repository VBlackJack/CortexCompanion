// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Text;
using System.Text.Json;

namespace CortexCompanion.Services;

/// <summary>Provides atomic application-owned JSON writes and shared run-file reads.</summary>
internal static class SyncRunPersistence
{
    internal const string WorkerStateFileName = "worker.json";
    internal const string ResultFileName = "result.json";
    internal const string StandardErrorFileName = "stderr.log";
    internal const string StandardOutputFileName = "stdout.log";
    internal const string ActiveRunFileName = "active-run.json";

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    internal static Task WriteJsonAtomicAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken) =>
        WriteJsonCoreAsync(path, value, overwrite: true, cancellationToken);

    /// <summary>Writes the file only when it does not exist, and reports whether it did.</summary>
    /// <remarks>Used for terminal results so a result written by the worker is never replaced.</remarks>
    internal static Task<bool> WriteJsonCreateNewAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken) =>
        WriteJsonCoreAsync(path, value, overwrite: false, cancellationToken);

    private static async Task<bool> WriteJsonCoreAsync<T>(
        string path,
        T value,
        bool overwrite,
        CancellationToken cancellationToken)
    {
        string absolutePath = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(absolutePath)
            ?? throw new InvalidOperationException("A durable run file must have a parent directory.");
        Directory.CreateDirectory(directory);
        string temporaryPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (FileStream stream = new(
                temporaryPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 4_096,
                FileOptions.Asynchronous | FileOptions.WriteThrough))
            {
                await JsonSerializer.SerializeAsync(stream, value, JsonOptions, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                stream.Flush(flushToDisk: true);
            }

            if (overwrite)
            {
                File.Move(temporaryPath, absolutePath, overwrite: true);
                return true;
            }

            try
            {
                File.Move(temporaryPath, absolutePath, overwrite: false);
                return true;
            }
            catch (IOException) when (File.Exists(absolutePath))
            {
                return false;
            }
        }
        finally
        {
            BestEffortFile.Delete(temporaryPath);
        }
    }

    internal static async Task<T?> ReadJsonAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        if (!File.Exists(path))
        {
            return null;
        }

        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4_096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken);
    }

    /// <summary>Reads the whole file when it is small, otherwise only the complete lines of its end.</summary>
    /// <remarks>
    /// The cut can fall inside a line or inside a character, so everything up to the first line
    /// break is dropped. The byte before the window is read too: when it is that line break,
    /// the first line of the window is whole and is kept.
    /// </remarks>
    internal static async Task<string> ReadTailAsync(
        string path,
        int maximumBytes,
        CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4_096,
            FileOptions.Asynchronous);
        long length = stream.Length;
        if (length <= maximumBytes)
        {
            using StreamReader reader = new(stream, detectEncodingFromByteOrderMarks: true);
            return await reader.ReadToEndAsync(cancellationToken);
        }

        byte[] buffer = new byte[maximumBytes + 1];
        stream.Seek(length - buffer.Length, SeekOrigin.Begin);
        int read = await stream.ReadAtLeastAsync(
            buffer,
            buffer.Length,
            throwOnEndOfStream: false,
            cancellationToken);
        int lineBreak = Array.IndexOf(buffer, (byte)'\n', 0, read);
        return lineBreak < 0
            ? string.Empty
            : Encoding.UTF8.GetString(buffer, lineBreak + 1, read - lineBreak - 1);
    }

    internal static async Task<string> ReadTextAsync(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path))
        {
            return string.Empty;
        }

        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            bufferSize: 4_096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        using StreamReader reader = new(stream, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }
}
