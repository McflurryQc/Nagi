using System;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using Nagi.Core;
using Playnite.SDK.Events;
using Xunit;

namespace Nagi.Core.Tests
{
    public sealed class ScrollableMessageTests
    {
        [Theory]
        [InlineData(ControllerInput.DPadUp, -1)]
        [InlineData(ControllerInput.LeftStickUp, -1)]
        [InlineData(ControllerInput.RightStickUp, -1)]
        [InlineData(ControllerInput.DPadDown, 1)]
        [InlineData(ControllerInput.LeftStickDown, 1)]
        [InlineData(ControllerInput.RightStickDown, 1)]
        [InlineData(ControllerInput.DPadLeft, 0)]
        [InlineData(ControllerInput.A, 0)]
        [InlineData(ControllerInput.RightStickLeft, 0)]
        public void UpAndDownScrollAndOtherInputPassesThrough(ControllerInput input, int direction)
        {
            Assert.Equal(direction, ScrollableMessage.Direction(input));
        }

        [Fact]
        public void TheMessageKeepsItsPlaceInsideAScrollArea()
        {
            OnSta(() =>
            {
                var caption = new TextBlock();
                var text = new TextBlock { Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
                var buttons = new StackPanel();
                var grid = new Grid();
                grid.Children.Add(caption);
                grid.Children.Add(text);
                grid.Children.Add(buttons);
                Grid.SetRow(text, 1);

                var scroller = ScrollableMessage.Wrap(text);

                Assert.Same(scroller, grid.Children[1]);
                Assert.Same(text, scroller.Content);
                Assert.Equal(1, Grid.GetRow(scroller));
                Assert.Equal(new Thickness(0, 4, 0, 0), scroller.Margin);
                Assert.Equal(new Thickness(0), text.Margin);
                Assert.Equal(ScrollableMessage.MaxHeight, scroller.MaxHeight);
                Assert.False(scroller.Focusable);
                Assert.Equal(ScrollBarVisibility.Disabled, scroller.HorizontalScrollBarVisibility);
            });
        }

        [Fact]
        public void TextOutsideAPanelIsLeftAlone()
        {
            OnSta(() =>
            {
                var text = new TextBlock();
                var border = new Border { Child = text };

                Assert.Null(ScrollableMessage.Wrap(text));
                Assert.Same(text, border.Child);
            });
        }

        private static void OnSta(Action body)
        {
            Exception failure = null;
            var thread = new Thread(() =>
            {
                try
                {
                    body();
                }
                catch (Exception error)
                {
                    failure = error;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            if (failure != null) throw new Exception(failure.Message, failure);
        }
    }
}
