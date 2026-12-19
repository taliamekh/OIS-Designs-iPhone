using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using TMPro;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        const float CatalogueRowHeight = 164;
        const int CatalogueColumns = 2;
        const int MaximumRecent = 24;
        const int MaximumRetainedThumbnails = 16;
        readonly CatalogueFilter catalogueFilter = new();
        readonly CatalogueSearchIndex catalogueSearchIndex = new();
        static readonly ProfilerMarker CatalogueFilterMarker = new("OIS.Catalogue.Filter");
        static readonly ProfilerMarker CatalogueLayoutMarker = new("OIS.Catalogue.ResultLayout");
        static readonly ProfilerMarker CatalogueRowsMarker = new("OIS.Catalogue.ResultRows");
        readonly HashSet<string> favourites = new(StringComparer.Ordinal);
        readonly List<string> recent = new();
        readonly List<FurnitureRow> furnitureRows = new();
        IDisposable catalogueThumbnails;
        int catalogueFirst = -1, catalogueEnd = -1;
        IReadOnlyList<FurnitureAsset> matches = Array.Empty<FurnitureAsset>();
        ScrollRect catalogueViewport;
        FurnitureSearchKeyboard catalogueKeyboard;
        CatalogueSearchUpdates catalogueSearchUpdates;
        TMP_Text noFurniture;
        TMP_Text catalogueSummary;
        Button clearCatalogueEmpty;
        CatalogueFacet? cataloguePicker;
        bool showFilters;
        bool resetCatalogueScroll;
        float catalogueScroll = 1;
        string maxWidth = "", maxDepth = "", maxHeight = "";

        internal static string CataloguePreferenceKey => PhoneLayout.DemoStorage ? "Ois.Demo.Catalogue" : "Ois.Catalogue";

        [Serializable]
        sealed class CataloguePreferences
        {
            public string[] favourites;
            public string[] recent;
        }

        void ReadCataloguePreferences()
        {
            var data = JsonUtility.FromJson<CataloguePreferences>(
                PlayerPrefs.GetString(CataloguePreferenceKey, "{}")) ?? new CataloguePreferences();
            favourites.UnionWith(data.favourites ?? Array.Empty<string>());
            recent.AddRange((data.recent ?? Array.Empty<string>()).Take(MaximumRecent));
        }

        void SaveCataloguePreferences()
        {
            PlayerPrefs.SetString(CataloguePreferenceKey, JsonUtility.ToJson(new CataloguePreferences
            {
                favourites = favourites.OrderBy(id => id, StringComparer.Ordinal).ToArray(),
                recent = recent.ToArray()
            }));
            PlayerPrefs.Save();
        }

        void RememberRecent(FurnitureAsset asset)
        {
            recent.Remove(asset.CatalogueId);
            recent.Insert(0, asset.CatalogueId);
            if (recent.Count > MaximumRecent) recent.RemoveAt(recent.Count - 1);
            SaveCataloguePreferences();
        }

        void Furnish()
        {
            var controls = Top(lower, "Furniture search", PhoneLayout.SheetHeader, 48);
            var searchArea = Top(Span(controls, "Search field", 12, 115), "Search furniture", 1, 44);
            var search = Input<CatalogueSearchInputField>(searchArea, catalogueFilter.Query, "Search furniture");
            search.shouldHideSoftKeyboard = false;
            search.textViewport.offsetMax = new Vector2(-44, search.textViewport.offsetMax.y);
            var clearSearch = Tool(Right(searchArea, "Clear search", 0, 0, 44, 44), Kind.Close, () =>
            { search.text = ""; search.Select(); search.ActivateInputField(); }, bare: true);
            clearSearch.gameObject.SetActive(catalogueFilter.Query.Length > 0);
            Tool(Right(controls, "Filter furniture", 63, 1, 44, 44), Kind.Settings, () =>
            {
                cataloguePicker = null;
                showFilters = !showFilters;
                if (showFilters) expanded = true;
                Show(Page.Furnish);
            });
            var saved = Right(controls, "Favourites", 12, 1, 44, 44);
            Control(saved, () =>
            {
                catalogueFilter.Favourites = !catalogueFilter.Favourites;
                catalogueFilter.Recent = false;
                showFilters = false;
                cataloguePicker = null;
                ResetCatalogue();
            }, chosen: catalogueFilter.Favourites);
            Icon(saved, Kind.Heart, catalogueFilter.Favourites ? Accent : Ink);

            catalogueSearchUpdates = search.gameObject.AddComponent<CatalogueSearchUpdates>();
            catalogueSearchUpdates.Configure(search, value =>
            {
                catalogueFilter.Query = value;
                clearSearch.gameObject.SetActive(value.Length > 0);
                catalogueScroll = 1;
            }, () => Refilter(1));
            catalogueSummary = Label(Top(lower, "Catalogue result summary", PhoneLayout.SheetHeader + 49, 25, 13),
                "", 0, 25, 11, Muted);
            catalogueSummary.overflowMode = TextOverflowModes.Truncate;
            if (showFilters || cataloguePicker.HasValue) Refilter(catalogueScroll);
            const float bodyTop = PhoneLayout.SheetHeader + 75;
            if (cataloguePicker is CatalogueFacet facet)
            {
                CatalogueOptions(facet, bodyTop);
                return;
            }
            if (showFilters)
            {
                CatalogueControls(bodyTop);
                return;
            }

            var roomRow = Top(lower, "Room filter", bodyTop, 45, 12);
            string scope = catalogueFilter.Recent ? "Recent" : catalogueFilter.Favourites ? "Saved" : "Room";
            Label(Left(roomRow, "Room filter label", 0, 0, 50, 41), scope, 0, 41, 12, Muted);
            PickerButton(Top(Span(roomRow, "Rooms", 50, 0), "Catalogue room", 0, 44), Chosen(CatalogueFacet.Room),
                () => ChooseFacet(CatalogueFacet.Room));
            var content = SheetBody(CatalogueRowHeight, bodyTop + 48);
            catalogueThumbnails = FurniturePayload.Shared.RetainCompletedThumbnails(MaximumRetainedThumbnails);
            catalogueViewport = scroll;
            noFurniture = Label(content, "No matching furniture", 3, 44, 13, Muted, inset: 14);
            clearCatalogueEmpty = ActionAt(content, "Clear search & filters", 52, ClearCatalogueFilters, inset: 13);
            Refilter(catalogueScroll);
            catalogueViewport.onValueChanged.AddListener(_ => UpdateCatalogueRows());
            var keyboardHost = Bottom(lower, "Furniture keyboard host", 0, FurnitureSearchKeyboard.PreferredHeight);
            PanelSurface(keyboardHost);
            var keyboardGlass = keyboardHost.gameObject.AddComponent<CanvasGroup>();
            keyboardGlass.alpha = 0; keyboardGlass.blocksRaycasts = false;
            var resultsHost = (RectTransform)catalogueViewport.transform;
            Vector2 originalBottom = resultsHost.offsetMin;
            bool wasExpanded = expanded;
            float originalHeight = sheetPreferred;
            catalogueKeyboard = FurnitureSearchKeyboard.Attach(search, keyboardHost, font, open =>
            {
                if (!isActiveAndEnabled || !keyboardHost || !keyboardHost.gameObject.activeInHierarchy || !resultsHost) return;
                keyboardGlass.alpha = open ? 1 : 0; keyboardGlass.blocksRaycasts = open;
                resultsHost.offsetMin = originalBottom + Vector2.up * (open ? FurnitureSearchKeyboard.PreferredHeight : 0);
                expanded = open || wasExpanded;
                sheetPreferred = open ? 740 : originalHeight;
                UpdateViewport();
                UpdateCatalogueRows();
            });
        }

        void CatalogueControls(float bodyTop)
        {
            var body = SheetBody(398, bodyTop);
            ActionAt(body, "Results", 1, () =>
            {
                showFilters = false;
                Show(Page.Furnish);
            }, 0, .34f, primary: true, inset: 12);
            ActionAt(body, "Recent", 1, () =>
            {
                catalogueFilter.Recent = !catalogueFilter.Recent;
                catalogueFilter.Favourites = false;
                showFilters = false;
                ResetCatalogue();
            }, .34f, .67f, inset: 12, id: "Recent furniture");
            ActionAt(body, "Clear filters", 1, ClearCatalogueFilters, .67f, 1, inset: 12);
            var facets = new[] { CatalogueFacet.Category, CatalogueFacet.Subtype, CatalogueFacet.Room,
                CatalogueFacet.Theme, CatalogueFacet.BedSize, CatalogueFacet.BedType, CatalogueFacet.Colour, CatalogueFacet.Material };
            for (int i = 0; i < facets.Length; ++i)
            {
                var facet = facets[i];
                float y = 49 + i / 2 * 52;
                float left = i % 2 * .5f;
                var area = Top(body, facet == CatalogueFacet.Room ? "Filter room" : FacetName(facet), y, 44, 9, left, left + .5f);
                PickerButton(area, catalogueFilter.Choices.ContainsKey(facet) ? Chosen(facet) : FacetName(facet),
                    () => ChooseFacet(facet));
            }
            Label(body, unit == MeasurementUnit.Metres ? "Maximum dimensions (m)" : "Maximum dimensions (ft/in)",
                259, 27, 13, Ink, inset: 13);
            var limitError = Label(body, "", 338, 44, 12, Rgb(0x9d3739), inset: 13);
            FitField("Width", maxWidth, 0, value => maxWidth = value, metres => catalogueFilter.Width = metres);
            FitField("Depth", maxDepth, 1, value => maxDepth = value, metres => catalogueFilter.Depth = metres);
            FitField("Height", maxHeight, 2, value => maxHeight = value, metres => catalogueFilter.Height = metres);

            void FitField(string label, string value, int i, Action<string> remember, Action<double?> apply)
            {
                var field = Input(Top(body, "Maximum " + label.ToLowerInvariant(), 289, 44, 8, i / 3f, (i + 1) / 3f),
                    value, label);
                field.keyboardType = TouchScreenKeyboardType.NumbersAndPunctuation;
                field.onValueChanged.AddListener(text =>
                {
                    remember(text);
                    bool valid = Measurement.Read(text, 0, unit, out double metres) && metres > 0;
                    apply(valid ? metres : null);
                    limitError.text = string.IsNullOrWhiteSpace(text) || valid ? "" : "Enter a positive maximum.";
                    catalogueScroll = 1;
                    Refilter(1);
                });
            }
        }

        void CatalogueOptions(CatalogueFacet facet, float bodyTop)
        {
            var available = FurnitureAsset.Browse.AsEnumerable();
            if (facet == CatalogueFacet.Subtype && catalogueFilter.Choices.TryGetValue(CatalogueFacet.Category, out var category))
                available = available.Where(asset => CatalogueFilter.Values(asset, CatalogueFacet.Category).Contains(category));
            var values = available.SelectMany(a => CatalogueFilter.Values(a, facet))
                .Distinct(StringComparer.Ordinal).OrderBy(DisplayValue, StringComparer.Ordinal).ToArray();
            ActionAt(lower, "Back to " + (showFilters ? "filters" : "results"), bodyTop, () =>
            {
                cataloguePicker = null;
                Show(Page.Furnish);
            }, inset: 12, icon: Kind.Back);
            var content = SheetBody((values.Length + 1) * 49 + 4, bodyTop + 48);
            Option(null, 0);
            for (int i = 0; i < values.Length; ++i) Option(values[i], i + 1);

            void Option(string value, int i)
            {
                var label = value == null ? "Any " + FacetName(facet).ToLowerInvariant() : DisplayValue(value);
                var rect = Top(content, label, i * 49 + 1, 44, 12);
                var selected = catalogueFilter.Choices.TryGetValue(facet, out string current) ? current == value : value == null;
                Control(rect, () =>
                {
                    if (value == null) catalogueFilter.Choices.Remove(facet);
                    else catalogueFilter.Choices[facet] = value;
                    if (facet == CatalogueFacet.Category) catalogueFilter.Choices.Remove(CatalogueFacet.Subtype);
                    cataloguePicker = null;
                    ResetCatalogue();
                }, chosen: selected);
                Label(rect, label, 0, 44, 14, Ink, inset: 11);
            }
        }

        void PickerButton(RectTransform rect, string label, Action click)
        {
            Control(rect, click);
            Label(Span(rect, "Filter value", 10, 31), label, 0, 44, 13, Ink).overflowMode = TextOverflowModes.Truncate;
            Icon(Right(rect, "Options", 3, 0, 26, 44), Kind.Down, Muted, 16);
        }

        void ChooseFacet(CatalogueFacet facet)
        {
            cataloguePicker = facet;
            expanded = true;
            Show(Page.Furnish);
        }

        string Chosen(CatalogueFacet facet) =>
            catalogueFilter.Choices.TryGetValue(facet, out var choice) ? DisplayValue(choice) :
                facet == CatalogueFacet.Room ? "All rooms" : "All";

        static string FacetName(CatalogueFacet facet) => facet switch
        {
            CatalogueFacet.BedSize => "Bed size",
            CatalogueFacet.BedType => "Bed type",
            _ => facet.ToString()
        };

        static string DisplayValue(string value) => value switch
        {
            "entry" => "Entry hall",
            "utility" => "Laundry / utility",
            "full" => "Full / double",
            _ => string.Join(" ", value.Split('-').Select(word =>
                word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..]))
        };

        void ResetCatalogue()
        {
            catalogueScroll = 1;
            resetCatalogueScroll = true;
            Show(Page.Furnish);
        }

        void ClearCatalogueFilters()
        {
            catalogueFilter.Choices.Clear();
            catalogueFilter.Query = maxWidth = maxDepth = maxHeight = "";
            catalogueFilter.Width = catalogueFilter.Depth = catalogueFilter.Height = null;
            catalogueFilter.Favourites = catalogueFilter.Recent = false;
            ResetCatalogue();
        }

        void Refilter(float position)
        {
            catalogueFirst = catalogueEnd = -1;
            using (CatalogueFilterMarker.Auto())
            {
                catalogueSearchIndex.Prepare(FurnitureAsset.Browse);
                var tokens = catalogueFilter.Tokens();
                string query = catalogueFilter.Query.Trim();
                var matching = FurnitureAsset.Browse.Where(asset => catalogueSearchIndex.Matches(asset, catalogueFilter, favourites, recent, tokens));
                var ranked = catalogueFilter.Recent
                    ? matching.OrderBy(asset => recent.IndexOf(asset.CatalogueId))
                    : matching.OrderByDescending(asset => string.Equals(asset.Name, query, StringComparison.OrdinalIgnoreCase))
                        .ThenByDescending(asset => asset.CatalogueId.StartsWith("ois.decor.", StringComparison.Ordinal) ||
                            asset.CatalogueId is "ois.design.bath-open-towel-shelf" or "ois.design.ladder-reference-shelf" or "ois.design.staggered-reference-shelf")
                        .ThenBy(asset => asset.Entry == null);
                matches = ranked.ToArray();
            }
            using var layoutSample = CatalogueLayoutMarker.Auto();
            if (catalogueSummary)
            {
                var active = catalogueFilter.Choices.Select(pair => FacetName(pair.Key) + ": " + DisplayValue(pair.Value)).ToList();
                if (catalogueFilter.Favourites) active.Add("Saved");
                if (catalogueFilter.Recent) active.Add("Recent");
                if (catalogueFilter.Width.HasValue) active.Add("W ≤ " + Measure(catalogueFilter.Width.Value));
                if (catalogueFilter.Depth.HasValue) active.Add("D ≤ " + Measure(catalogueFilter.Depth.Value));
                if (catalogueFilter.Height.HasValue) active.Add("H ≤ " + Measure(catalogueFilter.Height.Value));
                catalogueSummary.text = matches.Count + " matches · " + (active.Count == 0 ? "All furniture" : active.Count + (active.Count == 1 ? " filter: " : " filters: ") + string.Join(" · ", active)) +
                    (showFilters || cataloguePicker.HasValue ? " · Open Results to browse" : "");
            }
            if (!catalogueViewport) return;
            noFurniture.gameObject.SetActive(matches.Count == 0);
            if (clearCatalogueEmpty) clearCatalogueEmpty.gameObject.SetActive(matches.Count == 0);
            catalogueViewport.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
                Mathf.Max(1, Mathf.CeilToInt(matches.Count / (float)CatalogueColumns)) * CatalogueRowHeight);
            catalogueViewport.StopMovement();
            // This content is top-anchored and sized directly; positioning it
            // needs no forced layout/mesh rebuild of the entire application.
            float range = Mathf.Max(0, catalogueViewport.content.rect.height - catalogueViewport.viewport.rect.height);
            var offset = catalogueViewport.content.anchoredPosition;
            offset.y = range * (1 - Mathf.Clamp01(position));
            catalogueViewport.content.anchoredPosition = offset;
            UpdateCatalogueRows();
        }

        void UpdateCatalogueRows()
        {
            if (!catalogueViewport) return;
            using var sample = CatalogueRowsMarker.Auto();
            float offset = Mathf.Max(0, catalogueViewport.content.anchoredPosition.y);
            float height = catalogueViewport.viewport.rect.height;
            int first = Mathf.Max(0, Mathf.FloorToInt(offset / CatalogueRowHeight) - 1) * CatalogueColumns;
            int end = Mathf.Min(matches.Count, (Mathf.CeilToInt((offset + height) / CatalogueRowHeight) + 1) * CatalogueColumns);
            if (first == catalogueFirst && end == catalogueEnd) return;
            catalogueFirst = first;
            catalogueEnd = end;
            int count = Mathf.Max(0, end - first);
            while (furnitureRows.Count < count) furnitureRows.Add(MakeFurnitureRow(catalogueViewport.content));
            // Reuse rows by index modulo the pool size, so a one-row scroll only changes edge thumbnails.
            for (int i = first; i < end; ++i)
            {
                var row = furnitureRows[i % furnitureRows.Count];
                BindFurnitureRow(row, matches[i], i);
            }
            for (int j = count; j < furnitureRows.Count; ++j)
                furnitureRows[(first + j) % furnitureRows.Count].Clear();
        }

        FurnitureRow MakeFurnitureRow(RectTransform content)
        {
            var rect = Top(content, "Furniture result", 0, CatalogueRowHeight - 10, 10, 0, .5f);
            var row = new FurnitureRow { Rect = rect };
            Control(rect, () => BeginPlacement(row.Asset));
            var art = Top(rect, "Furniture thumbnail", 7, 86, 8);
            Fill(art, Warm, round: true);
            var fallback = Place(art, "Legacy furniture", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            row.Fallback = fallback.gameObject;
            Icon(fallback, Kind.Bench, Accent, 28);
            row.Thumbnail = Place(art, "Picture", Vector2.one * .5f, Vector2.one * .5f, Vector2.zero, Vector2.zero)
                .gameObject.AddComponent<RawImage>();
            row.Thumbnail.raycastTarget = false;
            row.Name = Label(Span(rect, "Furniture details", 10, 10), "", 98, 24, 13, Ink, true);
            row.Name.textWrappingMode = TextWrappingModes.NoWrap;
            row.Name.overflowMode = TextOverflowModes.Truncate;
            row.Details = Label(Span(rect, "Furniture dimensions", 10, 10), "", 124, 23, 11, Muted);
            row.Details.textWrappingMode = TextWrappingModes.NoWrap;
            row.Details.overflowMode = TextOverflowModes.Truncate;
            row.Heart = Right(rect, "Save favourite", 3, 4, 44, 44);
            Tool(row.Heart, Kind.Heart, () =>
            {
                if (!favourites.Add(row.Asset.CatalogueId)) favourites.Remove(row.Asset.CatalogueId);
                SaveCataloguePreferences();
                UpdateHeart(row);
                if (catalogueFilter.Favourites) Refilter(catalogueViewport.verticalNormalizedPosition);
            });
            row.HeartGraphic = row.Heart.GetComponentInChildren<MeasuredIcon>();
            return row;
        }

        void BindFurnitureRow(FurnitureRow row, FurnitureAsset asset, int index)
        {
            if (row.Asset != asset)
            {
                row.Clear();
                row.Asset = asset;
                row.Rect.name = "Preview " + asset.Name;
                row.Name.text = asset.Name;
                var entry = asset.Entry;
                var descriptor = entry == null ? DisplayValue(asset.Category) : DisplayValue(entry.Theme) +
                    (entry.BedSize == null ? "" : " · " + DisplayValue(entry.BedSize));
                row.Details.text = $"{descriptor} · {Measure(asset.Width)}";
                row.Fallback.SetActive(entry == null);
                if (entry != null) row.LoadThumbnail(entry);
                UpdateHeart(row);
            }
            if (row.Index != index)
            {
                row.Index = index;
                float top = (index / CatalogueColumns) * CatalogueRowHeight;
                float left = (index % CatalogueColumns) / (float)CatalogueColumns;
                RoomOverlay.Place(row.Rect, new(left, 1), new(left + 1f / CatalogueColumns, 1),
                    new(10, -top - CatalogueRowHeight + 10), new(-10, -top));
            }
            row.Rect.gameObject.SetActive(true);
        }

        void UpdateHeart(FurnitureRow row)
        {
            bool saved = favourites.Contains(row.Asset.CatalogueId);
            row.Heart.name = (saved ? "Remove favourite " : "Save favourite ") + row.Asset.Name;
            row.HeartGraphic.color = saved ? Accent : Muted;
        }

        void ReleaseCatalogueRows()
        {
            catalogueSearchUpdates?.Cancel(); catalogueSearchUpdates = null;
            catalogueKeyboard?.Close(); catalogueKeyboard = null;
            foreach (var row in furnitureRows) row.Clear();
            furnitureRows.Clear();
            catalogueThumbnails?.Dispose();
            catalogueThumbnails = null;
            catalogueFirst = catalogueEnd = -1;
            catalogueViewport = null;
        }

        sealed class FurnitureRow
        {
            internal int Index = -1;
            internal FurnitureAsset Asset;
            internal RectTransform Rect, Heart;
            internal RawImage Thumbnail;
            internal GameObject Fallback;
            internal TMP_Text Name, Details;
            internal MeasuredIcon HeartGraphic;
            FurniturePayload.SharedFiles<Texture2D>.Lease thumbnail;

            internal async void LoadThumbnail(CatalogueEntry entry)
            {
                var read = thumbnail = FurniturePayload.Shared.OpenThumbnail(entry);
                try
                {
                    var texture = await read.Ready;
                    if (read.Released || !Thumbnail) return;
                    Thumbnail.texture = texture;
                    float scale = 82f / Mathf.Max(texture.width, texture.height);
                    Thumbnail.rectTransform.sizeDelta = new Vector2(texture.width, texture.height) * scale;
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    if (!read.Released) Debug.LogWarning($"Could not load the thumbnail for {entry.Name}. {error.Message}");
                }
            }

            internal void Clear()
            {
                thumbnail?.Dispose();
                thumbnail = null;
                Asset = null;
                Index = -1;
                if (Thumbnail) Thumbnail.texture = null;
                if (Rect) Rect.gameObject.SetActive(false);
            }
        }
    }
}
