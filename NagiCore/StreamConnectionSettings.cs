using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Playnite.SDK;

namespace Nagi.Core
{
    public sealed class StreamConnectionSettings : UserControl, ISettings
    {
        private readonly StreamDeviceStore store;
        private readonly TextBox port;
        private readonly PasswordBox token;
        private readonly TextBlock message;
        private readonly Button test;
        private readonly TextBox fingerprint;
        private readonly Button confirm;
        private StreamConnection original;
        private StreamConnection tested;
        private CancellationTokenSource pending;
        private string confirmedPin;
        private bool remove;

        public StreamConnectionSettings(StreamDeviceStore store)
        {
            this.store = store;
            var panel = new StackPanel { Margin = new Thickness(16), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
            Content = panel;
            panel.Children.Add(new TextBlock { Text = "Vibepollo", FontSize = 20, FontWeight = FontWeights.Bold });
            panel.Children.Add(Paragraph("Create a Vibepollo API token with GET access to /api/clients/list."));
            panel.Children.Add(Paragraph("Local HTTPS port"));
            port = new TextBox { MaxLength = 5, Width = 96, HorizontalAlignment = HorizontalAlignment.Left };
            panel.Children.Add(port);
            panel.Children.Add(Paragraph("Vibepollo token"));
            token = new PasswordBox { MaxLength = 512 };
            panel.Children.Add(token);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
            test = CreateButton("Test connection");
            test.Click += Test;
            var clear = CreateButton("Remove token");
            clear.Click += (sender, args) =>
            {
                InvalidateTest();
                token.Clear();
                remove = true;
                Say("The token will be removed when you save.");
            };
            actions.Children.Add(test);
            actions.Children.Add(clear);
            panel.Children.Add(actions);

            message = Paragraph("");
            panel.Children.Add(message);
            fingerprint = new TextBox { IsReadOnly = true, Visibility = Visibility.Collapsed };
            panel.Children.Add(fingerprint);
            confirm = CreateButton("Confirm certificate");
            confirm.Visibility = Visibility.Collapsed;
            confirm.Click += (sender, args) =>
            {
                confirmedPin = fingerprint.Text;
                HideFingerprint();
                Say("Certificate confirmed. Test the connection again to verify the token.");
            };
            panel.Children.Add(confirm);
            port.TextChanged += (sender, args) => InvalidateTest();
            token.PasswordChanged += (sender, args) => InvalidateTest();
            BeginEdit();
        }

        public void BeginEdit()
        {
            original = store.ReadConnection();
            token.Clear();
            port.Text = original.Port.ToString(CultureInfo.InvariantCulture);
            InvalidateTest();
            Say(string.IsNullOrEmpty(original.ProtectedToken) ? "No token saved." : "A token is saved. Enter a new token to replace it.");
        }

        public void CancelEdit() => BeginEdit();

        private bool HasChanges => remove || tested != null || token.Password.Length > 0 ||
            port.Text.Trim() != original.Port.ToString(CultureInfo.InvariantCulture);

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (HasChanges && !remove && tested == null)
                errors.Add(Words.Say("Test the Vibepollo connection successfully before saving."));
            return errors.Count == 0;
        }

        public void EndEdit()
        {
            if (!remove && tested == null) return;
            try
            {
                store.WriteConnection(remove ? new StreamConnection { Port = original.Port } : tested);
                BeginEdit();
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                MessageBox.Show(Words.Say("Nagi could not save the Vibepollo connection."), "Vibepollo");
            }
        }

        private async void Test(object sender, RoutedEventArgs args)
        {
            if (pending != null) return;
            if (!int.TryParse(port.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var chosenPort) ||
                chosenPort < 1 || chosenPort > 65535)
            {
                Say("Enter a valid local HTTPS port.");
                return;
            }

            var entered = token.Password.Trim();
            var existing = chosenPort == original.Port && !remove && entered.Length == 0;
            var key = existing ? Secret.Unprotect(original.ProtectedToken, SecretPurpose.Vibepollo) : entered;
            if (!VibepolloClient.ValidToken(key))
            {
                Say("Enter a Vibepollo token.");
                return;
            }

            var pin = confirmedPin ?? (chosenPort == original.Port ? original.Pin : null);
            tested = null;
            HideFingerprint();
            Say("Checking Vibepollo…");
            using (var request = new CancellationTokenSource())
            {
                pending = request;
                test.IsEnabled = false;
                try
                {
                    var result = await VibepolloClient.Read(chosenPort, key, pin, request.Token);
                    if (request.IsCancellationRequested) return;
                    if (result.ReadClientList)
                    {
                        tested = new StreamConnection
                        {
                            Port = chosenPort,
                            Pin = pin,
                            ProtectedToken = existing ? original.ProtectedToken : Secret.Protect(key, SecretPurpose.Vibepollo)
                        };
                        remove = false;
                        Say("Vibepollo accepted the token. Save to use this connection.");
                    }
                    else if (result.Status == StreamStatus.CertificateRejected && !string.IsNullOrEmpty(result.Fingerprint))
                    {
                        fingerprint.Text = result.Fingerprint;
                        fingerprint.Visibility = confirm.Visibility = Visibility.Visible;
                        Say("Compare this SHA-256 fingerprint with your Vibepollo certificate before confirming.");
                    }
                    else Say(StreamingSettings.StatusOf(result.Status));
                }
                catch (OperationCanceledException) when (request.IsCancellationRequested) { }
                catch (System.Security.Cryptography.CryptographicException)
                {
                    Say("Windows could not protect the Vibepollo token.");
                }
                finally
                {
                    pending = null;
                    test.IsEnabled = true;
                }
            }
        }

        private void InvalidateTest()
        {
            pending?.Cancel();
            tested = null;
            confirmedPin = null;
            remove = false;
            HideFingerprint();
            Say(string.IsNullOrEmpty(original?.ProtectedToken) ? "No token saved." : "Test the connection before saving changes.");
        }

        private void HideFingerprint() => fingerprint.Visibility = confirm.Visibility = Visibility.Collapsed;

        private void Say(string text) => message.Text = Words.Say(text);

        private static TextBlock Paragraph(string text) => new TextBlock
        {
            Text = Words.Say(text), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4)
        };

        private static Button CreateButton(string label) => new Button
        {
            Content = Words.Say(label), Margin = new Thickness(0, 0, 8, 0), HorizontalAlignment = HorizontalAlignment.Left
        };
    }
}
