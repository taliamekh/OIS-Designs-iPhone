using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ois.Rooms
{
    public sealed class CatalogueIndex
    {
        public string Version;
        public string SourceCommit;
        public string ManifestSha256;
        public bool Pilot;
        public CatalogueEntry[] Entries;
        public CatalogueEntry[] ArchivedEntries;
    }

    public sealed class CatalogueEntry
    {
        public string Id, Version, Sha256, File, Name, DesignId, FamilyId, VariantOf;
        public string Category, Subtype, Theme, BedSize, BedType;
        public string[] Rooms, Aliases, Materials, Colours, Slots;
        public double Width, Depth, Height, MinX, MaxX, MinZ, MaxZ;
        public int Triangles, ModelBytes, ThumbnailBytes;
        public string ThumbnailSha256;
        public bool CountEligible;
        public bool WallMounted, MountHeightRequired;
        public double MountElevation, MountHeightReference;
        public FurnitureSupportSurface[] SupportSurfaces;
        public FurnitureSolid[] Solids;
        public string Revision => Id + "@" + Version + "#" + Sha256;
    }

    public enum CatalogueFacet { Room, Category, Subtype, BedSize, BedType, Theme, Colour, Material }

    public sealed class CatalogueFilter
    {
        static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
        {
            ["lounge"] = "living", ["nursery"] = "children", ["couch"] = "sofa", ["double"] = "full",
            ["laundry"] = "utility", ["hall"] = "entry"
        };

        public readonly Dictionary<CatalogueFacet, string> Choices = new();
        public string Query = "";
        public double? Width, Depth, Height;
        public bool Favourites, Recent;

        public bool Matches(FurnitureAsset asset, ISet<string> favourites, IList<string> recent, string[] tokens)
        {
            if (Favourites && !favourites.Contains(asset.CatalogueId) || Recent && !recent.Contains(asset.CatalogueId) ||
                Width < asset.Width || Depth < asset.Depth || Height < asset.Height) return false;
            if (Choices.Any(pair => !Values(asset, pair.Key).Contains(pair.Value, StringComparer.Ordinal))) return false;

            var entry = asset.Entry;
            var text = entry == null ? asset.Name + " " + asset.Category :
                string.Join(" ", new[] { asset.Name, asset.Category, entry.Subtype, entry.Theme, entry.BedSize, entry.BedType }
                    .Concat(entry.Rooms).Concat(entry.Aliases).Concat(entry.Colours).Concat(entry.Materials));
            text = text.Replace('-', ' ');
            return tokens.All(token => text.Contains(token, StringComparison.OrdinalIgnoreCase));
        }

        public string[] Tokens() => Regex.Split(Query.Trim(), @"[\s-]+")
            .Where(token => token.Length > 0)
            .Select(token => Aliases.TryGetValue(token, out var alias) ? alias : token).ToArray();

        public static IEnumerable<string> Values(FurnitureAsset asset, CatalogueFacet facet)
        {
            var entry = asset.Entry;
            if (facet == CatalogueFacet.Category) return One(asset.Category.ToLowerInvariant());
            if (entry == null) return Array.Empty<string>();
            return facet switch
            {
                CatalogueFacet.Room => entry.Rooms.Select(room => room switch
                    { "entry-hall" => "entry", "laundry-utility" => "utility", _ => room }),
                CatalogueFacet.Subtype => One(entry.Subtype),
                CatalogueFacet.Theme => One(entry.Theme),
                CatalogueFacet.BedSize => One(entry.BedSize),
                CatalogueFacet.BedType => One(entry.BedType),
                CatalogueFacet.Colour => entry.Colours,
                CatalogueFacet.Material => entry.Materials,
                _ => Array.Empty<string>()
            };
        }

        static IEnumerable<string> One(string value) =>
            value == null ? Array.Empty<string>() : new[] { value };
    }
}
