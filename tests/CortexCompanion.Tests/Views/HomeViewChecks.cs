// Copyright 2026 Julien Bombled
// Licensed under the Apache License, Version 2.0.

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CortexCompanion.Commands;
using CortexCompanion.Models;
using CortexCompanion.Views;

namespace CortexCompanion.Tests.Views;

/// <summary>Checks what only a shown Home view can tell.</summary>
internal static class HomeViewChecks
{
    /// <summary>"Show all" hands the keyboard to the first line it made appear.</summary>
    public static void Verify(Action<Window> pump)
    {
        Lines lines = new();
        HomeView view = new() { DataContext = lines };
        Window window = new() { Content = view, Width = 900, Height = 900, ShowInTaskbar = false };
        try
        {
            window.Show();
            window.Activate();
            pump(window);
            Button showAll = Descendants(view).OfType<Button>().Single(button => ReferenceEquals(button.Command, lines.ShowAllAttentionCommand));
            Assert.IsTrue(showAll.Focus());

            showAll.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            showAll.Command.Execute(null);
            pump(window);

            Assert.IsInstanceOfType<Button>(Keyboard.FocusedElement);
            Assert.AreEqual(AttentionCause.NewerCortex, ((Button)Keyboard.FocusedElement).CommandParameter);
        }
        finally
        {
            window.Close();
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            yield return child;
            foreach (DependencyObject descendant in Descendants(child))
            {
                yield return descendant;
            }
        }
    }

    /// <summary>Stands for the view model: three lines shown, a fourth one on request.</summary>
    private sealed class Lines : INotifyPropertyChanged
    {
        private static readonly AttentionItem[] All =
        [
            Item(AttentionCause.FolderMissing), Item(AttentionCause.ForcedFolder),
            Item(AttentionCause.EmptySpace), Item(AttentionCause.NewerCortex),
        ];

        public Lines() => ShowAllAttentionCommand = new AsyncRelayCommand(() =>
        {
            VisibleAttention = All;
            HasMoreAttention = false;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
            return Task.CompletedTask;
        });

        public event PropertyChangedEventHandler? PropertyChanged;

        public IReadOnlyList<AttentionItem> VisibleAttention { get; private set; } = All[..3];

        public bool HasAttention { get; } = true;

        public bool HasMoreAttention { get; private set; } = true;

        public ICommand ShowAllAttentionCommand { get; }

        private static AttentionItem Item(AttentionCause cause) => new(cause, false, "Title", "Detail", "Open", null, null);
    }
}
