// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Runtime.ExceptionServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml.Linq;

namespace CortexCompanion.Tests.Themes;

/// <summary>Guards theme contrast and the resource wiring that selects interactive state colors.</summary>
[TestClass]
public sealed class ThemeContrastTests
{
    private const double MinimumContrastRatio = 4.5;
    private const double MinimumNonTextContrastRatio = 3.0;
    private static readonly string[] ThemeFiles = ["DarkTheme.xaml", "LightTheme.xaml"];
    private static readonly Regex HexColorPattern = new("#[0-9A-Fa-f]{6,8}", RegexOptions.CultureInvariant);

    // A focus ring is deliberately the info color: it is a semantic alias, not a naming slip.
    private static readonly Dictionary<string, string> DeliberateBrushColorAliases = new(StringComparer.Ordinal)
    {
        ["FocusIndicatorBrush"] = "InfoColor",
    };

    private static readonly ThemeContrastCase[] ContrastCases =
    [
        new("Primary button rest", "BackgroundBrush", "AccentBrush"),
        new("Primary button hover", "BackgroundBrush", "AccentHoverBrush"),
        new("Primary button pressed", "BackgroundBrush", "AccentPressedBrush"),
        new("Navigation button rest", "TextPrimaryBrush", "SurfaceBrush"),
        new("Navigation button hover", "TextPrimaryBrush", "HighlightBrush"),
        new("Navigation button pressed", "TextPrimaryBrush", "CardBrush"),
        new("Secondary button rest", "TextPrimaryBrush", "CardBrush"),
        new("Secondary button hover", "TextPrimaryBrush", "HighlightBrush"),
        new("Secondary button pressed", "TextPrimaryBrush", "CardBrush"),
        new("Text box rest", "TextPrimaryBrush", "SurfaceBrush"),
        new("Text box selection", "BackgroundBrush", "AccentBrush"),
        new("Combo box rest", "TextPrimaryBrush", "SurfaceBrush"),
        new("Combo item rest", "TextPrimaryBrush", "SurfaceBrush"),
        new("Combo item hover", "BackgroundBrush", "AccentHoverBrush"),
        new("Combo item selected", "BackgroundBrush", "AccentBrush"),
        new("ToolTip rest", "TextPrimaryBrush", "CardBrush"),
        // Semantic states carry meaning in the views, so they are guarded too.
        new("Secondary text on a card", "TextSecondaryBrush", "SurfaceBrush"),
        new("Secondary text on the page", "TextSecondaryBrush", "BackgroundBrush"),
        new("Secondary text on a highlighted row", "TextSecondaryBrush", "HighlightBrush"),
        new("Primary text on a highlighted row", "TextPrimaryBrush", "HighlightBrush"),
        new("Error text on a card", "ErrorBrush", "SurfaceBrush"),
        new("Error text on the page", "ErrorBrush", "BackgroundBrush"),
        new("Success text on a card", "SuccessBrush", "SurfaceBrush"),
        new("Info text on a card", "InfoBrush", "SurfaceBrush"),
        new("Warning text on a card", "WarningBrush", "SurfaceBrush"),
        new("Warning banner text", "BackgroundBrush", "WarningBrush"),
        new("Accent emphasis on a card", "AccentBrush", "SurfaceBrush"),
        // List and tree selection keep the row text colours on the highlight surface.
        new("List item selected", "TextPrimaryBrush", "HighlightBrush"),
        new("List item selected secondary text", "TextSecondaryBrush", "HighlightBrush"),
        new("Tree item selected", "TextPrimaryBrush", "HighlightBrush"),
        // The calendar popup paints on the surface brush.
        new("Calendar day rest", "TextPrimaryBrush", "SurfaceBrush"),
        new("Calendar day inactive", "TextSecondaryBrush", "SurfaceBrush"),
        new("Calendar day hover", "TextPrimaryBrush", "HighlightBrush"),
        new("Calendar day selected", "BackgroundBrush", "AccentBrush"),
        new("Date picker text", "TextPrimaryBrush", "SurfaceBrush"),
    ];

    // WCAG 1.4.11: borders and focus rings are non-text, so they answer to 3:1.
    private static readonly ThemeContrastCase[] NonTextContrastCases =
    [
        new("Card border on the page", "BorderBrush", "BackgroundBrush"),
        new("Border inside a card", "BorderBrush", "SurfaceBrush"),
        new("Border on a highlighted row", "BorderBrush", "HighlightBrush"),
        new("Border on a secondary button", "BorderBrush", "CardBrush"),
        new("Focus ring on the page", "FocusIndicatorBrush", "BackgroundBrush"),
        new("Focus ring on a card", "FocusIndicatorBrush", "SurfaceBrush"),
        new("Focus ring on a secondary button", "FocusIndicatorBrush", "CardBrush"),
        new("Focus ring on a highlighted row", "FocusIndicatorBrush", "HighlightBrush"),
        new("Selection border on a highlighted row", "AccentBrush", "HighlightBrush"),
        new("Today marker on the calendar", "AccentBrush", "SurfaceBrush"),
    ];

    /// <summary>Ensures every interactive text and background pair meets WCAG AA.</summary>
    [TestMethod]
    public void InteractiveThemeStatesMeetMinimumContrast()
    {
        RunInSta(() =>
        {
            foreach (string themeFile in ThemeFiles)
            {
                ResourceDictionary theme = LoadTheme(themeFile);

                foreach (ThemeContrastCase contrastCase in ContrastCases)
                {
                    Color foreground = GetBrush(theme, contrastCase.ForegroundKey).Color;
                    Color background = GetBrush(theme, contrastCase.BackgroundKey).Color;
                    double ratio = CalculateContrastRatio(foreground, background);

                    Assert.IsGreaterThanOrEqualTo(
                        MinimumContrastRatio,
                        ratio,
                        $"{themeFile} - {contrastCase.Name}: {contrastCase.ForegroundKey}/{contrastCase.BackgroundKey} " +
                        $"has contrast {ratio:F4}:1, below {MinimumContrastRatio:F1}:1.");
                }
            }
        });
    }

    /// <summary>Ensures borders and focus rings stay perceivable at the non-text floor.</summary>
    [TestMethod]
    public void NonTextThemeAffordancesMeetMinimumContrast()
    {
        RunInSta(() =>
        {
            foreach (string themeFile in ThemeFiles)
            {
                ResourceDictionary theme = LoadTheme(themeFile);

                foreach (ThemeContrastCase contrastCase in NonTextContrastCases)
                {
                    Color foreground = GetBrush(theme, contrastCase.ForegroundKey).Color;
                    Color background = GetBrush(theme, contrastCase.BackgroundKey).Color;
                    double ratio = CalculateContrastRatio(foreground, background);

                    Assert.IsGreaterThanOrEqualTo(
                        MinimumNonTextContrastRatio,
                        ratio,
                        $"{themeFile} - {contrastCase.Name}: {contrastCase.ForegroundKey}/{contrastCase.BackgroundKey} " +
                        $"has contrast {ratio:F4}:1, below {MinimumNonTextContrastRatio:F1}:1.");
                }
            }
        });
    }

    /// <summary>Ensures the primary and orphan-control styles use the measured theme brushes.</summary>
    [TestMethod]
    public void InteractiveStylesUseGuardedBrushes()
    {
        XDocument commonControls = XDocument.Load(GetCommonControlsPath());
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

        XElement primaryStyle = FindStyle(commonControls, presentation, xaml, "PrimaryButtonStyle");
        AssertSetterValue(primaryStyle, presentation, "Foreground", "{DynamicResource BackgroundBrush}");
        AssertTriggerBackground(primaryStyle, presentation, "IsMouseOver", "{DynamicResource AccentHoverBrush}");
        AssertTriggerBackground(primaryStyle, presentation, "IsPressed", "{DynamicResource AccentPressedBrush}");
        AssertTriggerSetterValue(
            primaryStyle,
            presentation,
            "IsMouseOver",
            "Foreground",
            "{DynamicResource BackgroundBrush}");
        AssertTriggerSetterValue(
            primaryStyle,
            presentation,
            "IsPressed",
            "Foreground",
            "{DynamicResource BackgroundBrush}");

        XElement textBoxStyle = FindImplicitStyle(commonControls, presentation, "TextBox");
        AssertSetterValue(textBoxStyle, presentation, "SelectionBrush", "{DynamicResource AccentBrush}");
        AssertSetterValue(textBoxStyle, presentation, "SelectionTextBrush", "{DynamicResource BackgroundBrush}");

        XElement comboItemStyle = FindImplicitStyle(commonControls, presentation, "ComboBoxItem");
        AssertTriggerBackground(comboItemStyle, presentation, "IsHighlighted", "{DynamicResource AccentHoverBrush}");
        AssertTriggerBackground(comboItemStyle, presentation, "IsSelected", "{DynamicResource AccentBrush}");
        AssertTriggerSetterValue(
            comboItemStyle,
            presentation,
            "IsHighlighted",
            "Foreground",
            "{DynamicResource BackgroundBrush}");
        AssertTriggerSetterValue(
            comboItemStyle,
            presentation,
            "IsSelected",
            "Foreground",
            "{DynamicResource BackgroundBrush}");

        XElement comboStyle = FindImplicitStyle(commonControls, presentation, "ComboBox");
        XElement selectionPresenter = comboStyle.Descendants(presentation + "ContentPresenter")
            .Single(element => string.Equals(
                (string?)element.Attribute("Content"),
                "{TemplateBinding SelectionBoxItem}",
                StringComparison.Ordinal));
        Assert.AreEqual(
            "{TemplateBinding ItemTemplateSelector}",
            (string?)selectionPresenter.Attribute("ContentTemplateSelector"));
    }

    /// <summary>Ensures focusable themed controls draw the app focus ring, not the 1 DIP default.</summary>
    /// <remarks>
    /// The WPF default focus visual is a black dotted line, imperceptible on the dark
    /// background. RadioButton and CheckBox also need a style trigger: their built-in
    /// templates replace FocusVisualStyle from a template trigger when they have content,
    /// and a template trigger outranks a plain style setter. The rendered outcome is
    /// measured in MainWindowSmokeTests through ThemeRenderProbe.
    /// </remarks>
    [TestMethod]
    public void FocusableThemedControlsDeclareTheAppFocusVisual()
    {
        XDocument commonControls = XDocument.Load(GetCommonControlsPath());
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        const string expected = "{StaticResource AppFocusVisualStyle}";

        foreach (string targetType in new[] { "RadioButton", "CheckBox", "GridSplitter", "ListBoxItem", "Expander" })
        {
            AssertSetterValue(FindImplicitStyle(commonControls, presentation, targetType), presentation, "FocusVisualStyle", expected);
        }

        foreach (string key in new[] { "DisclosureToggleStyle", "SourceTreeItemStyle", "CalendarDayButtonThemeStyle", "CalendarButtonThemeStyle" })
        {
            AssertSetterValue(FindStyle(commonControls, presentation, xaml, key), presentation, "FocusVisualStyle", expected);
        }

        foreach (string targetType in new[] { "RadioButton", "CheckBox" })
        {
            AssertTriggerSetterValue(
                FindImplicitStyle(commonControls, presentation, targetType),
                presentation,
                "HasContent",
                "FocusVisualStyle",
                expected);
        }

        XElement expanderHeader = FindImplicitStyle(commonControls, presentation, "Expander")
            .Descendants(presentation + "ToggleButton")
            .Single(element => string.Equals((string?)element.Attribute(xaml + "Name"), "HeaderSite", StringComparison.Ordinal));
        Assert.AreEqual("{StaticResource DisclosureToggleStyle}", (string?)expanderHeader.Attribute("Style"));

        XElement listItemStyle = FindImplicitStyle(commonControls, presentation, "ListBoxItem");
        AssertTriggerBackground(listItemStyle, presentation, "IsSelected", "{DynamicResource HighlightBrush}");
        AssertTriggerSetterValue(listItemStyle, presentation, "IsSelected", "Foreground", "{DynamicResource TextPrimaryBrush}");
        XElement treeItemStyle = FindStyle(commonControls, presentation, xaml, "SourceTreeItemStyle");
        AssertTriggerBackground(treeItemStyle, presentation, "IsSelected", "{DynamicResource HighlightBrush}");
    }

    /// <summary>Ensures controls without an implicit theme style declare their own foreground.</summary>
    /// <remarks>
    /// The implicit RadioButton and CheckBox styles only restate the focus visual. Either
    /// control otherwise falls through to the built-in WPF style, whose own Foreground
    /// setter outranks the inherited window brush and paints its labels in the system
    /// control colour over the fixed dark background. The centralized-literal test cannot
    /// see this: a missing brush is not a hex literal, which is exactly how it shipped.
    /// </remarks>
    [TestMethod]
    public void ControlsWithoutAnImplicitThemeStyleDeclareTheirOwnForeground()
    {
        XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        XName[] guardedControls =
        [
            presentation + "RadioButton",
            presentation + "CheckBox",
        ];
        string repositoryRoot = FindRepositoryRoot();
        string viewDirectory = Path.Combine(repositoryRoot, "src", "CortexCompanion", "Views");
        IEnumerable<string> paths = Directory.EnumerateFiles(viewDirectory, "*.xaml")
            .Append(Path.Combine(repositoryRoot, "src", "CortexCompanion", "MainWindow.xaml"));

        List<string> undeclared = [];
        foreach (string path in paths)
        {
            foreach (XElement control in XDocument.Load(path).Descendants()
                         .Where(element => guardedControls.Contains(element.Name)))
            {
                if (control.Attribute("Foreground") is not null || control.Attribute("Style") is not null)
                {
                    continue;
                }

                XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
                string name = (string?)control.Attribute(xaml + "Name") ?? control.Name.LocalName;
                undeclared.Add($"{Path.GetFileName(path)}: {name}");
            }
        }

        Assert.IsEmpty(
            undeclared,
            "These controls declare neither a Style nor a Foreground, so they render in the " +
            $"system colour instead of the theme: {string.Join(", ", undeclared)}.");
    }

    /// <summary>Ensures color literals stay centralized in the palette dictionary.</summary>
    [TestMethod]
    public void ThemeAndViewColorLiteralsAreCentralized()
    {
        string repositoryRoot = FindRepositoryRoot();
        string themeDirectory = Path.Combine(repositoryRoot, "src", "CortexCompanion", "Themes");
        string viewDirectory = Path.Combine(repositoryRoot, "src", "CortexCompanion", "Views");
        string mainWindowPath = Path.Combine(repositoryRoot, "src", "CortexCompanion", "MainWindow.xaml");
        string darkThemePath = Path.Combine(themeDirectory, "DarkTheme.xaml");
        string lightThemePath = Path.Combine(themeDirectory, "LightTheme.xaml");
        IEnumerable<string> paths = Directory.EnumerateFiles(themeDirectory, "*.xaml")
            .Concat(Directory.EnumerateFiles(viewDirectory, "*.xaml"))
            .Append(mainWindowPath)
            .Where(path => !string.Equals(path, darkThemePath, StringComparison.OrdinalIgnoreCase) &&
                           !string.Equals(path, lightThemePath, StringComparison.OrdinalIgnoreCase));

        foreach (string path in paths)
        {
            Match match = HexColorPattern.Match(File.ReadAllText(path));
            Assert.IsFalse(match.Success, $"Hex color literal {match.Value} found in {path}.");
        }
    }

    /// <summary>Ensures every brush is named after the color key it actually reads.</summary>
    [TestMethod]
    public void ThemeBrushNamesMatchTheirColorKeys()
    {
        foreach (string themeFile in ThemeFiles)
        {
            XDocument theme = XDocument.Load(GetThemePath(themeFile));
            XNamespace presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
            XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";

            foreach (XElement brush in theme.Descendants(presentation + "SolidColorBrush"))
            {
                string key = (string?)brush.Attribute(xaml + "Key")
                    ?? throw new AssertFailedException("A SolidColorBrush declares no x:Key.");
                string color = (string?)brush.Attribute("Color")
                    ?? throw new AssertFailedException($"{key} declares no Color.");
                if (DeliberateBrushColorAliases.TryGetValue(key, out string? aliased))
                {
                    Assert.AreEqual($"{{StaticResource {aliased}}}", color);
                    continue;
                }

                Assert.EndsWith(
                    "Brush",
                    key,
                    $"Theme brush {key} does not follow the <Name>Brush convention.");
                string expected = string.Concat(key.AsSpan(0, key.Length - "Brush".Length), "Color");
                Assert.AreEqual(
                    $"{{StaticResource {expected}}}",
                    color,
                    $"{themeFile}: Theme brush {key} reads {color} instead of {expected}; the name misleads every caller.");
            }
        }
    }

    private static ResourceDictionary LoadTheme(string themeFileName)
    {
        string themePath = GetThemePath(themeFileName);
        ParserContext parserContext = new()
        {
            BaseUri = new Uri(themePath, UriKind.Absolute),
        };

        using FileStream stream = File.OpenRead(themePath);
        object loaded = XamlReader.Load(stream, parserContext);
        return loaded as ResourceDictionary
            ?? throw new InvalidOperationException($"{themeFileName} did not load as a ResourceDictionary.");
    }

    private static SolidColorBrush GetBrush(ResourceDictionary theme, string key) =>
        theme[key] as SolidColorBrush
        ?? throw new InvalidOperationException($"Theme resource {key} is not a SolidColorBrush.");

    private static double CalculateContrastRatio(Color foreground, Color background)
    {
        double foregroundLuminance = CalculateRelativeLuminance(foreground);
        double backgroundLuminance = CalculateRelativeLuminance(background);
        double lighter = Math.Max(foregroundLuminance, backgroundLuminance);
        double darker = Math.Min(foregroundLuminance, backgroundLuminance);
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double CalculateRelativeLuminance(Color color) =>
        (0.2126 * ConvertSrgbChannel(color.R)) +
        (0.7152 * ConvertSrgbChannel(color.G)) +
        (0.0722 * ConvertSrgbChannel(color.B));

    private static double ConvertSrgbChannel(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045
            ? value / 12.92
            : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static XElement FindStyle(
        XDocument document,
        XNamespace presentation,
        XNamespace xaml,
        string key) =>
        document.Descendants(presentation + "Style")
            .Single(element => string.Equals((string?)element.Attribute(xaml + "Key"), key, StringComparison.Ordinal));

    private static XElement FindImplicitStyle(
        XDocument document,
        XNamespace presentation,
        string targetType) =>
        document.Descendants(presentation + "Style")
            .Single(element =>
                element.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml")) is null &&
                string.Equals((string?)element.Attribute("TargetType"), targetType, StringComparison.Ordinal));

    private static void AssertTriggerBackground(
        XElement style,
        XNamespace presentation,
        string triggerProperty,
        string expectedValue) =>
        AssertTriggerSetterValue(style, presentation, triggerProperty, "Background", expectedValue);

    private static void AssertTriggerSetterValue(
        XElement style,
        XNamespace presentation,
        string triggerProperty,
        string setterProperty,
        string expectedValue)
    {
        XElement trigger = style.Descendants(presentation + "Trigger")
            .Single(element => string.Equals((string?)element.Attribute("Property"), triggerProperty, StringComparison.Ordinal));
        XElement setter = trigger.Elements(presentation + "Setter")
            .Single(element => string.Equals((string?)element.Attribute("Property"), setterProperty, StringComparison.Ordinal));

        Assert.AreEqual(expectedValue, (string?)setter.Attribute("Value"));
    }

    private static void AssertSetterValue(
        XElement style,
        XNamespace presentation,
        string property,
        string expectedValue)
    {
        XElement setter = style.Elements(presentation + "Setter")
            .Single(element => string.Equals((string?)element.Attribute("Property"), property, StringComparison.Ordinal));

        Assert.AreEqual(expectedValue, (string?)setter.Attribute("Value"));
    }

    private static string GetCommonControlsPath() => Path.Combine(
        FindRepositoryRoot(),
        "src",
        "CortexCompanion",
        "Themes",
        "CommonControls.xaml");

    private static string GetThemePath(string themeFileName) => Path.Combine(
        FindRepositoryRoot(),
        "src",
        "CortexCompanion",
        "Themes",
        themeFileName);

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);

        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root could not be located.");
    }

    private static void RunInSta(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private sealed record ThemeContrastCase(string Name, string ForegroundKey, string BackgroundKey);
}
