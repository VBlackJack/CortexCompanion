// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using CortexCompanion.Controls;
using CortexCompanion.Localization;
using CortexCompanion.Models;
using CortexCompanion.Services;

namespace CortexCompanion.Tests.Themes;

/// <summary>Guards the shared frame of the pages: buttons, decorative lines, headers and banners.</summary>
[TestClass]
[DoNotParallelize]
public sealed class VisualSystemTests
{
    private const double MinimumTextContrast = 4.5;
    private const double MinimumNonTextContrast = 3.0;
    private const string DividerKey = "DividerBrush";

    private static readonly XNamespace Presentation = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";

    private static readonly string[] ThemeFiles = ["DarkTheme.xaml", "LightTheme.xaml"];

    private static readonly string[] PageViews =
        ["HomeView", "SearchView", "PagesView", "SyncView", "HistoryView", "SchedulingView", "SettingsView"];

    [STATestMethod]
    public void NoButtonStyleSetsAMargin()
    {
        ResourceDictionary theme = LoadTheme("DarkTheme.xaml");
        List<Style> styles = [.. theme.MergedDictionaries[0].Values.OfType<Style>().Where(style => style.TargetType == typeof(Button))];
        List<string> offenders = [];

        foreach (Style style in styles)
        {
            for (Style? current = style; current is not null; current = current.BasedOn)
            {
                offenders.AddRange(current.Setters.OfType<Setter>()
                    .Where(setter => setter.Property == FrameworkElement.MarginProperty)
                    .Where(setter => !IsZeroMargin(setter.Value, theme))
                    .Select(setter => $"{setter.Value}"));
            }
        }

        Assert.IsGreaterThanOrEqualTo(4, styles.Count);
        Assert.IsEmpty(offenders, "Spacing belongs to the container: " + string.Join(", ", offenders));
    }

    [STATestMethod]
    public void TheDecorativeBrushIsNeverUsedByAFocusableControl()
    {
        XDocument controls = XDocument.Load(SourcePath("Themes", "CommonControls.xaml"));
        IEnumerable<XElement> styled = controls.Descendants(Presentation + "Style")
            .Where(style => IsFocusableType(StyleTargetName(style)));
        IEnumerable<XElement> local = ViewPaths()
            .SelectMany(path => XDocument.Load(path).Descendants())
            .Where(element => element.Name.Namespace == Presentation && IsFocusableType(element.Name.LocalName));

        List<string> offenders =
        [
            .. styled.Where(style => style.DescendantsAndSelf().Attributes().Any(UsesDivider))
                .Select(StyleTargetName),
            .. local.Where(element => element.Attributes().Any(UsesDivider)).Select(element => element.Name.LocalName),
        ];

        Assert.IsTrue(controls.Descendants().Attributes().Any(UsesDivider), "The decorative brush must be in use.");
        Assert.IsEmpty(offenders, "A focusable control needs the 3:1 border: " + string.Join(", ", offenders));
    }

    [TestMethod]
    public void TheDetailsOfHomeShowTheStateOfTheTaskOnlyThroughItsOwnLine()
    {
        XDocument home = XDocument.Load(SourcePath("Views", "HomeView.xaml"));
        XElement line = home.Descendants(Presentation + "TextBlock").Single(element =>
            element.Attribute("Text")?.Value.Contains("StateText", StringComparison.Ordinal) == true);

        Assert.AreEqual("{Binding Scheduling.HomeStateText}", line.Attribute("Text")!.Value);
        Assert.Contains("Scheduling.HasHomeStateText", line.Attribute("Visibility")?.Value ?? string.Empty,
            StringComparison.Ordinal);
    }

    [TestMethod]
    public void EveryPageStartsWithOnePageHeader()
    {
        foreach (string view in PageViews)
        {
            XDocument document = XDocument.Load(SourcePath("Views", view + ".xaml"));
            XElement? first = document.Root!.Descendants().FirstOrDefault(element =>
                element.Name.LocalName is "PageHeader" or "TextBlock" or "Button" or "TextBox" or "Border" or "Expander");

            Assert.AreEqual("PageHeader", first?.Name.LocalName, $"{view} must open with its header.");
            Assert.HasCount(1, document.Descendants().Where(element => element.Name.LocalName == "PageHeader"), view);
        }
    }

    [TestMethod]
    public void EveryRowOfButtonsIsAnActionRow()
    {
        List<string> offenders = [];
        foreach (string path in ViewPaths())
        {
            foreach (XElement element in XDocument.Load(path).Descendants())
            {
                if (element.Name.LocalName == "ActionRow")
                {
                    continue;
                }

                List<XElement> children = [.. element.Elements()];
                bool adjacent = children.Zip(children.Skip(1)).Any(pair =>
                    pair.First.Name == Presentation + "Button" && pair.Second.Name == Presentation + "Button");
                bool horizontal = element.Name.LocalName == "WrapPanel" ||
                    (string?)element.Attribute("Orientation") == "Horizontal";
                if (adjacent || (horizontal && children.Any(child => child.Name == Presentation + "Button")))
                {
                    offenders.Add($"{Path.GetFileName(path)}: a row of buttons in a {element.Name.LocalName}");
                }
            }
        }

        Assert.IsEmpty(offenders, string.Join(", ", offenders));
    }

    [STATestMethod]
    public void LinkTextAndSeverityIconsKeepTheirContrast()
    {
        foreach (string themeFile in ThemeFiles)
        {
            ResourceDictionary theme = LoadTheme(themeFile);
            foreach (string background in new[] { "BackgroundBrush", "SurfaceBrush" })
            {
                double link = Contrast(theme, "AccentBrush", background);
                Assert.IsGreaterThanOrEqualTo(MinimumTextContrast, link, $"{themeFile} link on {background}: {link:F2}");
            }

            foreach (string severity in new[] { "InfoBrush", "SuccessBrush", "WarningBrush", "ErrorBrush" })
            {
                double icon = Contrast(theme, severity, "SurfaceBrush");
                Assert.IsGreaterThanOrEqualTo(MinimumNonTextContrast, icon, $"{themeFile} {severity} icon: {icon:F2}");
            }
        }
    }

    [STATestMethod]
    public void FieldsAndListsShareTheControlCorner()
    {
        ResourceDictionary common = LoadTheme("DarkTheme.xaml").MergedDictionaries[0];

        foreach (Type type in new[] { typeof(TextBox), typeof(PasswordBox), typeof(ListBox) })
        {
            Control control = (Control)Activator.CreateInstance(type)!;
            control.Style = (Style)common[type];
            control.ApplyTemplate();
            Border border = (Border)VisualTreeHelper.GetChild(control, 0);

            Assert.AreEqual((CornerRadius)common["CornerRadiusControl"], border.CornerRadius, type.Name);
        }
    }

    [STATestMethod]
    public void ThePageScrollBarSitsInThePageMargin()
    {
        ResourceDictionary common = LoadTheme("DarkTheme.xaml").MergedDictionaries[0];
        double thickness = (double)common["ScrollBarThickness"];

        ScrollBar bar = new() { Style = (Style)common[typeof(ScrollBar)] };
        // Ending initialization is what brings in the Windows default style and its minimum width.
        bar.BeginInit();
        bar.EndInit();
        bar.Measure(new Size(double.PositiveInfinity, 100));
        Assert.AreEqual(thickness, bar.DesiredSize.Width, "The bar must fit the gutter.");
        Assert.AreEqual(thickness, ((GridLength)common["ScrollGutterWidth"]).Value);
        Assert.AreEqual(new Thickness(0, 0, -thickness, 0), (Thickness)common["MarginScrollGutter"]);
    }

    [STATestMethod]
    public void TheActionRowGapComesFromTheSharedStyle()
    {
        ResourceDictionary common = LoadTheme("DarkTheme.xaml").MergedDictionaries[0];
        Style style = (Style)common[typeof(ActionRow)];
        Setter gap = style.Setters.OfType<Setter>().Single(setter => setter.Property == ActionRow.GapProperty);

        Assert.AreEqual(8.0, common["ActionRowGap"]);
        Assert.AreEqual(8.0, gap.Value);
    }

    [STATestMethod]
    public void ThePageHeaderIsReadAsALevelOneHeadingWithItsTitle()
    {
        PageHeader header = new() { Title = "Title", Description = "Description" };

        AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(header);

        Assert.IsNotNull(peer);
        Assert.AreEqual("Title", peer.GetName());
        Assert.AreEqual(AutomationHeadingLevel.Level1, peer.GetHeadingLevel());
        Assert.AreEqual(AutomationControlType.Group, peer.GetAutomationControlType());
    }

    [STATestMethod]
    public void TheHeaderDescriptionStaysInTheControlViewInsideTheTemplate()
    {
        PageHeader header = new() { Title = "Title", Description = "Description" };
        Show(header);

        ReadableTextBlock description = Find<ReadableTextBlock>(header);
        AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(description);

        Assert.AreEqual("Description", peer.GetName());
        Assert.IsTrue(peer.IsControlElement(), "A screen reader must still find the description.");
    }

    [STATestMethod]
    public void TheStatusBannerNameSaysTheSeverityInTheCurrentLanguage()
    {
        CultureInfo previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach ((string culture, string word) in new[] { ("en", "Warning: "), ("fr", "Attention : ") })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
                StatusBanner banner = new() { Severity = StatusSeverity.Warning, Title = "Title", Detail = "Detail" };

                AutomationPeer? peer = UIElementAutomationPeer.CreatePeerForElement(banner);
                Pump(banner);

                Assert.IsNotNull(peer);
                Assert.AreEqual(word + "Title Detail", peer.GetName());
                Assert.AreEqual(
                    peer.GetName(),
                    CortexCompanion.Accessibility.LiveRegionBehavior.GetAnnouncement(banner));
            }

            foreach (StatusSeverity severity in Enum.GetValues<StatusSeverity>())
            {
                Assert.AreNotEqual(": x", UiStrings.FormatStatusBannerName(severity, "x").Trim());
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [STATestMethod]
    public void OneChangeOfStateIsAnnouncedOnceWithItsFinalName()
    {
        StatusBanner banner = new();
        List<string> announced = [];
        CortexCompanion.Accessibility.LiveRegionBehavior.EventRaiser = element =>
        {
            if (ReferenceEquals(element, banner))
            {
                announced.Add(CortexCompanion.Accessibility.LiveRegionBehavior.GetAnnouncement(element));
            }
        };
        try
        {
            banner.Severity = StatusSeverity.Error;
            banner.Title = "Title";
            banner.Detail = "Detail";
            Pump(banner);

            string[] expected = [UiStrings.FormatStatusBannerName(StatusSeverity.Error, "Title Detail")];
            CollectionAssert.AreEqual(expected, announced);

            announced.Clear();
            banner.Title = "Other";
            banner.Title = "Title";
            Pump(banner);

            Assert.IsEmpty(announced, "A name that did not change is not announced.");

            banner.IsQuiet = true;
            banner.Title = "Quiet";
            Pump(banner);

            Assert.IsEmpty(announced, "A quiet banner is not announced.");
            Assert.AreEqual(AutomationLiveSetting.Off, AutomationProperties.GetLiveSetting(banner));
        }
        finally
        {
            CortexCompanion.Accessibility.LiveRegionBehavior.ResetEventRaiser();
        }
    }

    [TestMethod]
    public void NoMessageIsPaintedOnARawWarningBlock()
    {
        string[] paths = [.. ViewPaths()];
        string[] reached = ["MainWindow.xaml", "SyncView.xaml", "PagesView.xaml", "SchedulingView.xaml"];
        CollectionAssert.IsSubsetOf(reached, paths.Select(path => Path.GetFileName(path)).ToArray());

        List<string> offenders = [];
        int borders = 0;
        foreach (string path in paths)
        {
            foreach (XElement border in XDocument.Load(path).Descendants(Presentation + "Border"))
            {
                borders++;
                if (border.DescendantsAndSelf().Attributes("Background")
                    .Any(attribute => attribute.Value.Contains("WarningBrush", StringComparison.Ordinal)))
                {
                    offenders.Add(Path.GetFileName(path));
                }
            }
        }

        Assert.IsGreaterThan(0, borders, "The scan no longer reaches any block.");
        Assert.IsEmpty(offenders, "Use a StatusBanner: " + string.Join(", ", offenders));
    }

    [STATestMethod]
    public void HighContrastMakesDecorativeLinesAsVisibleAsBorders()
    {
        try
        {
            foreach (string themeFile in ThemeFiles)
            {
                ResourceDictionary theme = LoadTheme(themeFile);
                ThemeService.HighContrastReader = () => false;
                ThemeService.ApplyContrastPreference(theme);
                Assert.AreNotSame(theme["BorderBrush"], theme[DividerKey]);

                ThemeService.HighContrastReader = () => true;
                ThemeService.ApplyContrastPreference(theme);

                Assert.AreSame(theme["BorderBrush"], theme[DividerKey], themeFile);
            }
        }
        finally
        {
            ThemeService.ResetHighContrastReader();
        }
    }

    private static void Pump(DispatcherObject owner) =>
        owner.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    private static void Show(FrameworkElement element)
    {
        ResourceDictionary theme = LoadTheme("DarkTheme.xaml");
        element.Resources.MergedDictionaries.Add(theme);
        element.Style = (Style)theme.MergedDictionaries[0][element.GetType()];
        element.Measure(new Size(600, 400));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
    }

    private static T Find<T>(DependencyObject parent)
        where T : DependencyObject
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(parent, index);
            if (child is T match)
            {
                return match;
            }

            if (VisualTreeHelper.GetChildrenCount(child) > 0)
            {
                T? nested = Find<T>(child);
                if (nested is not null)
                {
                    return nested;
                }
            }
        }

        return null!;
    }

    private static bool IsZeroMargin(object value, ResourceDictionary theme)
    {
        object? resolved = value is DynamicResourceExtension resource
            ? theme.MergedDictionaries[0][resource.ResourceKey]
            : value;
        return resolved is Thickness thickness && thickness == default;
    }

    private static bool UsesDivider(XAttribute attribute) =>
        attribute.Value.Contains(DividerKey, StringComparison.Ordinal);

    private static string StyleTargetName(XElement style)
    {
        string target = (string?)style.Attribute("TargetType") ?? string.Empty;
        return target.StartsWith("{x:Type ", StringComparison.Ordinal) ? string.Empty : target;
    }

    private static bool IsFocusableType(string name)
    {
        Type? type = typeof(Control).Assembly.GetType("System.Windows.Controls." + name) ??
            typeof(Control).Assembly.GetType("System.Windows.Controls.Primitives." + name);
        return type is not null && !type.IsAbstract && type.GetConstructor(Type.EmptyTypes) is not null &&
            Activator.CreateInstance(type) is Control { Focusable: true };
    }

    private static double Contrast(ResourceDictionary theme, string foreground, string background)
    {
        double first = Luminance(((SolidColorBrush)theme[foreground]).Color);
        double second = Luminance(((SolidColorBrush)theme[background]).Color);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private static double Luminance(Color color) =>
        (0.2126 * Channel(color.R)) + (0.7152 * Channel(color.G)) + (0.0722 * Channel(color.B));

    private static double Channel(byte channel)
    {
        double value = channel / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    // The compiled dictionary is loaded: the loose file cannot resolve the application's own
    // control types, which the markup compiler only accepts without an assembly name.
    private static ResourceDictionary LoadTheme(string themeFileName) =>
        (ResourceDictionary)Application.LoadComponent(new Uri(
            $"/CortexCompanion;component/Themes/{themeFileName}",
            UriKind.Relative));

    private static IEnumerable<string> ViewPaths() => Directory
        .EnumerateFiles(SourcePath("Views", string.Empty), "*.xaml")
        .Append(SourcePath(string.Empty, "MainWindow.xaml"));

    private static string SourcePath(string folder, string file)
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Build.props")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(
            directory?.FullName ?? throw new InvalidOperationException("Repository root could not be located."),
            "src",
            "CortexCompanion",
            folder,
            file);
    }
}
