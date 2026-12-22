// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

namespace CortexCompanion.Services;

/// <summary>Runs reads one after the other; it holds no resource to dispose.</summary>
public sealed class CompanionRuntimeGate
{
    private Task _last = Task.CompletedTask;

    /// <summary>Gets a task that ends with the latest read asked for so far; it never fails.</summary>
    public Task Idle => _last;

    /// <summary>Runs a read once the ones asked for before it have ended.</summary>
    public async Task<T> RunAsync<T>(Func<Task<T>> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        TaskCompletionSource ended = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task previous = Interlocked.Exchange(ref _last, ended.Task);
        try
        {
            await previous;
            return await read();
        }
        finally
        {
            ended.SetResult();
        }
    }
}
