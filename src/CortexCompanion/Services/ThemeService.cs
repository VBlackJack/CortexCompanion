// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Collections.ObjectModel;
using System.Windows;
using CortexCompanion.Constants;
using Microsoft.Win32;

namespace CortexCompanion.Services;

/// <summary>Resolves and applies the active Light or Dark resource dictionary.</summary>
public static class ThemeService
{
    private const string PersonalizeSubKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightThemeValue = "AppsUseLightTheme";
    private const string DarkThemeSource = "Themes/DarkTheme.xaml";
    private const string LightThemeSource = "Themes/LightTheme.xaml";

    private static readonly object FollowLock = new();
    private static Application? _followedApplication;
    private static bool _followsWindowTheme;

    /// <summary>Resolves a persisted theme preference or the Windows default to dark or light.</summary>
    public static string ResolveEffectiveTheme(string? configuredTheme, Func<bool?>? windowsLightThemeReader = null)
    {
        string? normalized = AppConstants.NormalizeUiTheme(configuredTheme);
        if (normalized is not null)
        {
            return normalized;
        }

        bool? appsUseLightTheme = (windowsLightThemeReader ?? ReadWindowsAppsUseLightTheme)();
        return appsUseLightTheme == true ? AppConstants.ThemeLight : AppConstants.ThemeDark;
    }

    /// <summary>Returns whether a persisted preference defers to the Windows personalization setting.</summary>
    public static bool FollowsWindowsTheme(string? configuredTheme) =>
        AppConstants.NormalizeUiTheme(configuredTheme) is null;

    /// <summary>Stops listening for Windows personalization changes; call once when the application exits.</summary>
    public static void StopFollowingWindowsTheme()
    {
        lock (FollowLock)
        {
            if (_followsWindowTheme)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                _followsWindowTheme = false;
            }

            _followedApplication = null;
        }
    }

    /// <summary>Applies the resolved theme dictionary to the application and updates open title bars.</summary>
    public static void ApplyTheme(Application? application, string? configuredTheme)
    {
        if (application is null)
        {
            return;
        }

        UpdateWindowsThemeFollowing(application, configuredTheme);

        string effective = ResolveEffectiveTheme(configuredTheme);
        bool useDark = string.Equals(effective, AppConstants.ThemeDark, StringComparison.Ordinal);
        string targetSource = useDark ? DarkThemeSource : LightThemeSource;

        Collection<ResourceDictionary> merged = application.Resources.MergedDictionaries;
        ResourceDictionary next = new() { Source = new Uri(targetSource, UriKind.Relative) };

        int existingIndex = -1;
        for (int index = 0; index < merged.Count; index++)
        {
            string? source = merged[index].Source?.OriginalString;
            if (source is not null &&
                (source.EndsWith(DarkThemeSource, StringComparison.OrdinalIgnoreCase) ||
                 source.EndsWith(LightThemeSource, StringComparison.OrdinalIgnoreCase)))
            {
                existingIndex = index;
                break;
            }
        }

        if (existingIndex >= 0)
        {
            merged[existingIndex] = next;
        }
        else
        {
            merged.Add(next);
        }

        foreach (Window window in application.Windows)
        {
            DarkTitleBarService.Apply(window, useDark);
        }
    }

    private static void UpdateWindowsThemeFollowing(Application application, string? configuredTheme)
    {
        lock (FollowLock)
        {
            bool follow = FollowsWindowsTheme(configuredTheme);
            _followedApplication = follow ? application : null;
            if (follow && !_followsWindowTheme)
            {
                SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
                _followsWindowTheme = true;
            }
            else if (!follow && _followsWindowTheme)
            {
                SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
                _followsWindowTheme = false;
            }
        }
    }

    private static void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General)
        {
            return;
        }

        Application? application;
        lock (FollowLock)
        {
            application = _followedApplication;
        }

        // The event is raised on a system thread; resources must be swapped on the UI thread.
        application?.Dispatcher.BeginInvoke(() =>
        {
            bool stillFollowing;
            lock (FollowLock)
            {
                stillFollowing = _followsWindowTheme && ReferenceEquals(_followedApplication, application);
            }

            if (stillFollowing)
            {
                ApplyTheme(application, null);
            }
        });
    }

    private static bool? ReadWindowsAppsUseLightTheme()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(PersonalizeSubKey);
            if (key?.GetValue(AppsUseLightThemeValue) is int value)
            {
                return value != 0;
            }
        }
        catch (Exception)
        {
            // Keep dark fallback when registry policy prevents reading user personalization.
        }

        return null;
    }
}
