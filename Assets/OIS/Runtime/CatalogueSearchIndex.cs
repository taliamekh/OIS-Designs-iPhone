using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;

namespace Ois.RoomPreview
{
    // Browse/asset identity changes on catalogue installation. Cache only that
    // immutable catalogue's text, never query results or mutable user filters.
    internal sealed class CatalogueSearchIndex
    {
        IReadOnlyList<FurnitureAsset> source;
        readonly Dictionary<FurnitureAsset, string> text = new();
        internal int Count => text.Count;

        internal void Prepare(IReadOnlyList<FurnitureAsset> assets)
        {
            if (ReferenceEquals(source, assets)) return;
            source = assets;
            text.Clear();
            foreach (var asset in assets)
            {
                var entry = asset.Entry;
                text.Add(asset, (entry == null ? asset.Name + " " + asset.Category :
                    string.Join(" ", new[] { asset.Name, asset.Category, entry.Subtype, entry.Theme, entry.BedSize, entry.BedType }
                        .Concat(entry.Rooms).Concat(entry.Aliases).Concat(entry.Colours).Concat(entry.Materials))).Replace('-', ' '));
            }
        }

        internal bool Matches(FurnitureAsset asset, CatalogueFilter filter, ISet<string> favourites,
            IList<string> recent, string[] tokens)
        {
            if (filter.Favourites && !favourites.Contains(asset.CatalogueId) ||
                filter.Recent && !recent.Contains(asset.CatalogueId) ||
                filter.Width < asset.Width || filter.Depth < asset.Depth || filter.Height < asset.Height) return false;
            foreach (var choice in filter.Choices)
                if (!CatalogueFilter.Values(asset, choice.Key).Contains(choice.Value, StringComparer.Ordinal)) return false;
            string value = text[asset];
            foreach (string token in tokens)
                if (!value.Contains(token, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }
    }
}
