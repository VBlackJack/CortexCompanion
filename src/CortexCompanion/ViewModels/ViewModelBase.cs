// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Runtime.CompilerServices;
using CortexCompanion.Commands;

namespace CortexCompanion.ViewModels;

/// <summary>
/// Implements the small property-notification surface needed by the dependency-free scaffold.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Signals that a command without its own failure message failed.</summary>
    public event EventHandler? CommandFailed;

    /// <summary>Creates a command whose unexpected failure is reported through <see cref="CommandFailed"/>.</summary>
    protected AsyncRelayCommand CreateReportedCommand(Func<Task> execute, Func<bool>? canExecute = null)
    {
        AsyncRelayCommand command = new(execute, canExecute);
        command.ExecutionFailed += OnCommandExecutionFailed;
        return command;
    }

    /// <summary>Creates a typed command whose unexpected failure is reported through <see cref="CommandFailed"/>.</summary>
    protected AsyncRelayCommand<T> CreateReportedCommand<T>(Func<T, Task> execute, Func<T, bool>? canExecute = null)
        where T : class
    {
        AsyncRelayCommand<T> command = new(execute, canExecute);
        command.ExecutionFailed += OnCommandExecutionFailed;
        return command;
    }

    private void OnCommandExecutionFailed(object? sender, EventArgs eventArgs) =>
        CommandFailed?.Invoke(this, EventArgs.Empty);

    /// <summary>Updates a property and raises a notification only when its value changes.</summary>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        return true;
    }

    /// <summary>Raises a notification for a calculated property.</summary>
    protected void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}

