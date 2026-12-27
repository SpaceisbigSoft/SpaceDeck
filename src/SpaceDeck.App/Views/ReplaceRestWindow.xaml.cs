using System.Windows;
using SpaceDeck.App.Services;

namespace SpaceDeck.App.Views;

/// <summary>After one missing sensor was replaced: lists what else used that device, and asks whether all of it follows.</summary>
public partial class ReplaceRestWindow : Window
{
    public ReplaceRestWindow(RestOfDevice rest)
    {
        ArgumentNullException.ThrowIfNull(rest);
        DataContext = rest;
        InitializeComponent();
        Appearance.Attach(this);
        DialogRoom.Fit(this);
        Question.Text = !rest.CanReplace ? "Some settings go by another reading"
            : rest.IsMoved ? $"Move the settings of {rest.NewDevice} along with it?"
            : rest.OldDevice == rest.NewDevice
            ? $"Also replace the other missing sensors of {rest.NewDevice}?"
            : $"Also use {rest.NewDevice} wherever {rest.OldDevice} is missing?";
        if (!rest.CanReplace)
        {
            // Nothing to replace them with. The notice stays until they are changed or kept.
            Title = "Settings for another reading";
            WhatHappens.Text = "Change or remove them where you set them, or keep them as they are.";
            ReplaceAll.Visibility = Visibility.Collapsed;
        }

        SwapText.Text = rest.Swapped?.Text;
        SwapText.Visibility = Keep.Visibility = rest.Swapped is null ? Visibility.Collapsed : Visibility.Visible;
        Unmatched.Text = $"Not on {rest.NewDevice}, so still missing: {string.Join(", ", rest.Unmatched)}.";
        Unmatched.Visibility = rest.Unmatched.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    public RestAnswer Answer { get; private set; }

    private void Replace_Click(object sender, RoutedEventArgs e) => Close(RestAnswer.Replace);

    private void Keep_Click(object sender, RoutedEventArgs e) => Close(RestAnswer.Keep);

    private void Close(RestAnswer answer)
    {
        Answer = answer;
        Close();
    }
}
