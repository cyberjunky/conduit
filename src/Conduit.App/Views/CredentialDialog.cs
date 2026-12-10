using Conduit.App.Services;
using Conduit.Core.OpenVpn;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Conduit.App.Views;

/// <summary>Asks for a username/password, a private-key passphrase or a challenge response, as the request says.</summary>
public static class CredentialDialog
{
    public static async Task<CredentialAnswer?> AskAsync(CredentialRequest r, CancellationToken ct)
    {
        var panel = new StackPanel { Spacing = 12, MinWidth = 360 };
        panel.Children.Add(new TextBlock
        {
            Text = r.Profile.Name,
            Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
            FontSize = 14,
        });
        if (r.Error is not null)
            panel.Children.Add(new InfoBar { Severity = InfoBarSeverity.Error, Message = r.Error, IsOpen = true, IsClosable = false });

        TextBox? user = null;
        PasswordBox? pass = null;
        Control? response = null;
        CheckBox? save = null;

        if (r.Kind is PromptKind.UserPass or PromptKind.Username)
        {
            user = new TextBox { Header = "Username", Text = r.Username ?? "", IsSpellCheckEnabled = false };
            panel.Children.Add(user);
        }
        if (r.Kind is PromptKind.UserPass or PromptKind.Passphrase)
        {
            pass = new PasswordBox { Header = r.Kind == PromptKind.Passphrase ? "Passphrase" : "Password" };
            panel.Children.Add(pass);
        }
        if (r.NeedsChallenge)
        {
            string header = string.IsNullOrWhiteSpace(r.ChallengeText) ? "Response" : r.ChallengeText;
            response = r.ChallengeEcho
                ? new TextBox { Header = header, IsSpellCheckEnabled = false }
                : new PasswordBox { Header = header };
            panel.Children.Add(response);
        }
        if (r.CanSave)
        {
            save = new CheckBox { Content = r.Kind == PromptKind.Passphrase ? "Remember passphrase" : "Remember password" };
            panel.Children.Add(save);
            panel.Children.Add(new TextBlock
            {
                Text = "Saved in Windows Credential Manager for your account only.",
                Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
                Margin = new Thickness(0, -10, 0, 0),
            });
        }

        var dialog = new ContentDialog
        {
            Title = r.Title,
            Content = panel,
            PrimaryButtonText = "Continue",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
        };
        // Focus the first empty field.
        dialog.Opened += (_, _) =>
        {
            Control? first = user is { Text.Length: 0 } ? user : (Control?)pass ?? response ?? user;
            first?.Focus(FocusState.Programmatic);
        };

        if (await Ui.ShowDialogAsync(dialog, ct) != ContentDialogResult.Primary) return null;
        string responseText = response switch { TextBox t => t.Text, PasswordBox p => p.Password, _ => "" };
        return new CredentialAnswer(user?.Text.Trim() ?? r.Username ?? "", pass?.Password ?? "", responseText, save?.IsChecked == true);
    }
}
