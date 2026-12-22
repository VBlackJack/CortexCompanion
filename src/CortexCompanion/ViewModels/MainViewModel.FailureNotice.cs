// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Windows.Input;
using CortexCompanion.Localization;
using CortexCompanion.Services;

namespace CortexCompanion.ViewModels;

/// <summary>Says once, in plain words, that an action without a message of its own failed.</summary>
public sealed partial class MainViewModel
{
    private string _failureNotice = string.Empty;

    /// <summary>Gets the current failure notice, or an empty string when there is nothing to say.</summary>
    public string FailureNotice
    {
        get => _failureNotice;
        private set
        {
            if (SetProperty(ref _failureNotice, value))
            {
                OnPropertyChanged(nameof(HasFailureNotice));
            }
        }
    }

    /// <summary>Gets whether a failure notice is waiting to be read.</summary>
    public bool HasFailureNotice => FailureNotice.Length > 0;

    /// <summary>Gets the command that closes the failure notice.</summary>
    public ICommand DismissFailureNoticeCommand { get; private set; } = null!;

    /// <summary>Gets the command that opens the folder holding the application logs.</summary>
    public ICommand OpenLogFolderCommand { get; private set; } = null!;

    /// <summary>Gets or sets the folder opened by <see cref="OpenLogFolderCommand"/>.</summary>
    internal string LogFolderPath { get; set; } = new AppPaths().LogsDirectory;

    /// <summary>Gets or sets how a folder is shown to the user.</summary>
    internal Action<string> OpenFolder { get; set; } = CurrentGenerationFolderService.OpenFolder;

    private void InitializeFailureNotice()
    {
        DismissFailureNoticeCommand = CreateReportedCommand(() =>
        {
            ClearFailureNotice();
            return Task.CompletedTask;
        });
        OpenLogFolderCommand = CreateReportedCommand(() =>
        {
            OpenFolder(LogFolderPath);
            return Task.CompletedTask;
        });
        ObserveFailures(this, Settings, History, Updates, Pages, Sync, Scheduling, Search);
    }

    private void ObserveFailures(params ViewModelBase[] sources)
    {
        foreach (ViewModelBase source in sources)
        {
            // A runtime may reuse a screen: never subscribe it twice.
            source.CommandFailed -= OnCommandFailed;
            source.CommandFailed += OnCommandFailed;
        }
    }

    private void IgnoreFailures(params ViewModelBase[] sources)
    {
        foreach (ViewModelBase source in sources)
        {
            source.CommandFailed -= OnCommandFailed;
        }
    }

    private void OnCommandFailed(object? sender, EventArgs eventArgs) =>
        FailureNotice = UiStrings.UnexpectedFailureNotice;

    private void ClearFailureNotice() => FailureNotice = string.Empty;
}
