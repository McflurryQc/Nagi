using System.Collections.Generic;
using System.Collections.Specialized;
using System.Windows;
using Xunit;

namespace Nagi.Core.Tests
{
    public class LiveStateTests
    {
        [Fact]
        public void OnlyAChangedPropertyRaisesItsName()
        {
            var live = new LiveState();
            var changes = new List<string>();
            live.PropertyChanged += (s, e) => changes.Add(e.PropertyName);

            live.HomeVisibility = Visibility.Collapsed;
            Assert.Empty(changes);
            live.HomeVisibility = Visibility.Visible;
            live.HomeVisibility = Visibility.Visible;
            Assert.Equal(Visibility.Visible, live.HomeVisibility);
            Assert.Equal(new[] { nameof(live.HomeVisibility) }, changes);
        }

        [Fact]
        public void EachReplacementRaisesOneResetWithTheNewContents()
        {
            var hints = new HintList();
            var snapshots = new List<object[]>();
            hints.CollectionChanged += (s, e) =>
            {
                Assert.Equal(NotifyCollectionChangedAction.Reset, e.Action);
                snapshots.Add(new List<object>(hints).ToArray());
            };

            hints.ReplaceAll(new[] { "A", "B" });
            hints.ReplaceAll(new[] { "X" });
            Assert.Equal(2, snapshots.Count);
            Assert.Equal(new object[] { "A", "B" }, snapshots[0]);
            Assert.Equal(new object[] { "X" }, snapshots[1]);
        }

        [Fact]
        public void ResourceWritesPreserveEqualBoxedValuesAndReplaceChangedOnes()
        {
            var resources = new ResourceDictionary();
            CheckWrite(resources, Visibility.Visible, Visibility.Visible, Visibility.Collapsed);
            CheckWrite(resources, new Thickness(8), new Thickness(8), new Thickness(16));
        }

        private static void CheckWrite(ResourceDictionary resources, object first, object equal, object changed)
        {
            const string key = "value";
            ResourceWriter.Set(resources, key, first);
            ResourceWriter.Set(resources, key, equal);
            Assert.Same(first, resources[key]);
            ResourceWriter.Set(resources, key, changed);
            Assert.Same(changed, resources[key]);
        }
    }
}
