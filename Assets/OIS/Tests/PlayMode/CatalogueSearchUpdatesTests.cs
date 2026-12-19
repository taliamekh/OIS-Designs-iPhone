using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Ois.RoomPreview.Tests
{
    public sealed class CatalogueSearchUpdatesTests : CataloguePreferenceFixture
    {
        GameObject owned;
        [TearDown] public void ReleaseField() { if (owned) Object.DestroyImmediate(owned); }

        [UnityTest]
        public IEnumerator TextEventsAreImmediateResultsCoalesceSubmitFlushesAndDisableCancels()
        {
            owned = new GameObject("Isolated search queue", typeof(RectTransform));
            var field = owned.AddComponent<TMP_InputField>();
            var queue = owned.AddComponent<CatalogueSearchUpdates>();
            var events = new List<string>(); var applied = new List<string>();
            queue.Configure(field, events.Add, () => applied.Add(field.text));
            field.text = "s"; field.text = "ss"; field.text = "sss";
            CollectionAssert.AreEqual(new[] { "s", "ss", "sss" }, events, "Never debounce the text/value stream.");
            Assert.That(applied, Is.Empty, "Filtering cannot run inside a key's text event.");
            Assert.That(queue.Coalesced, Is.EqualTo(2));
            yield return null;
            CollectionAssert.AreEqual(new[] { "sss" }, applied);
            Assert.That(queue.Applied, Is.EqualTo(1));
            // Even inside the result interval, Search synchronously renders the
            // exact latest text, not the last already rendered query.
            field.text = "chaise return sofa";
            field.onSubmit.Invoke(field.text);
            CollectionAssert.AreEqual(new[] { "sss", "chaise return sofa" }, applied);
            Assert.That(queue.Pending, Is.False);
            field.text = "must not run after page exit";
            owned.SetActive(false);
            Assert.That(queue.Cancelled, Is.EqualTo(1));
            yield return null;
            Assert.That(applied.Count, Is.EqualTo(2));
            field.text = "listener released";
            Assert.That(events[^1], Is.EqualTo("must not run after page exit"));
            owned.SetActive(true);
            queue.Configure(field, events.Add, () => applied.Add(field.text));
            field.text = "must not run after destruction";
            Object.DestroyImmediate(owned); owned = null;
            yield return null;
            Assert.That(applied.Count, Is.EqualTo(2));
        }

        [UnityTest]
        public IEnumerator CachedSearchMatchesDomainFilteringAcrossQueriesFacetsDimensionsSavedAndRecent()
        {
            yield return SceneManager.LoadSceneAsync("MeasuredRoom");
            var assets = FurnitureAsset.Browse;
            Assert.That(assets.Count, Is.GreaterThan(400));
            var index = new CatalogueSearchIndex(); index.Prepare(assets);
            var saved = new HashSet<string>(assets.Where((_, i) => i % 3 == 0).Select(asset => asset.CatalogueId));
            var recent = assets.Take(30).Select(asset => asset.CatalogueId).Reverse().ToList();
            foreach (string query in new[] { "", "s", "sofa", "couch", "chaise return sofa", "glass-display", "entry hall", "laundry", "oak", "nothingmatchesxyz" })
            {
                var filter = new CatalogueFilter { Query = query };
                Equal(filter);
                filter.Width = 2; filter.Depth = 1; filter.Height = 1.5; Equal(filter);
                filter.Width = filter.Depth = filter.Height = null;
                filter.Favourites = true; Equal(filter);
                filter.Favourites = false; filter.Recent = true; Equal(filter);
                filter.Recent = false;
                foreach (CatalogueFacet facet in Enum.GetValues(typeof(CatalogueFacet)))
                {
                    foreach (string value in assets.SelectMany(asset => CatalogueFilter.Values(asset, facet)).Distinct().Take(3))
                    { filter.Choices[facet] = value; Equal(filter); }
                    filter.Choices.Clear();
                }
            }
            Assert.That(index.Count, Is.EqualTo(assets.Count));
            index.Prepare(FurnitureAsset.All);
            Assert.That(index.Count, Is.EqualTo(FurnitureAsset.All.Count), "Replacing Browse identity invalidates cached search text.");
            index.Prepare(assets);
            Assert.That(index.Count, Is.EqualTo(assets.Count));

            void Equal(CatalogueFilter filter)
            {
                var tokens = filter.Tokens();
                CollectionAssert.AreEqual(assets.Where(asset => filter.Matches(asset, saved, recent, tokens)),
                    assets.Where(asset => index.Matches(asset, filter, saved, recent, tokens)),
                    "Cached search must preserve domain matching for " + filter.Query);
            }
        }
    }
}
