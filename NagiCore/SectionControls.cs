using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Nagi.Core
{
    internal static class SectionControls
    {
        internal static TextBlock Label(string text, string style = "NagiBodyText")
        {
            var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            label.SetResourceReference(FrameworkElement.StyleProperty, style);
            return label;
        }

        internal static TextBlock Caption(string text)
        {
            var label = Label(text, "NagiLabelText");
            label.SetResourceReference(TextBlock.ForegroundProperty, "NagiMutedInkBrush");
            return label;
        }

        internal static Button ActionButton(string text, Action run)
        {
            var button = CollectionButton(text, run, "NagiDialogButtonStyle");
            button.Height = 52;
            button.Margin = new Thickness(8);
            button.Content = Label(text, "NagiDialogActionText");
            return button;
        }

        internal static Button CollectionButton(string text, Action run, string style = "NagiCollectionButton")
        {
            var button = new Button { Margin = new Thickness(6) };
            button.SetResourceReference(FrameworkElement.StyleProperty, style);
            AutomationProperties.SetName(button, text);
            button.Click += (sender, args) => run();
            return button;
        }
    }
}
