using System;
using System.Collections.Generic;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Kind = Ois.RoomPreview.MeasuredIcon.Kind;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        // Presentation only: every project action uses the existing store and editor commands.

        void NewProject()
        {
            var body = FullPage("New project", 568, () => Show(Page.Projects));
            DrawCreationProjectTitle(body);
            Entry(body, "Create a room", 106, 88, Kind.Bench,
                CreateManualProject, "Create room or floor plan");
            Entry(body, "Draw a floor plan", 206, 88, Kind.Layout, DrawManualProject);
            Entry(body, "Upload floor plans", 306, 88, Kind.Upload,
                ChoosePlanSource, "Upload floor plan");
            Entry(body, "Scan Room", 406, 88, Kind.Scan, StartScan);
            Status(body, 505, 54);

        }

        void ChoosePlanSource()
        {
            CloseCreationProjectTitleKeyboard();
            var backdrop = Place(layout, "Upload source", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Fill(Place(backdrop, "Upload backdrop", Vector2.zero, Vector2.one,
                (window.min - safePixels.min) / scale, (window.max - safePixels.max) / scale),
                new Color(0, 0, 0, .2f), raycast: true);
            float half = Mathf.Min(142, (layout.rect.width - 24) / 2, (layout.rect.height - 16) / 2);
            half = Mathf.Max(110, half);
            var panel = Place(backdrop, "Upload dialog", Vector2.one * .5f, Vector2.one * .5f,
                -Vector2.one * half, Vector2.one * half);
            PanelSurface(panel);
            Label(panel, "Upload floor plan", half - 102, 42, 19, Ink, true, 12, center: true);
            ActionAt(panel, "Files", half - 46, () => Pick(PlanImportProvider), inset: 20);
            ActionAt(panel, "Photos", half + 6, () => Pick(PhotoImportProvider ?? new PlatformPlanImport(true)), inset: 20);
            ActionAt(panel, "Cancel", half + 58, () => Clear(backdrop), inset: 20);

            void Pick(IPlanImportProvider provider)
            {
                Clear(backdrop);
                StartPlanImport(provider);
            }
        }

        void CreateManualProject()
        {
            CloseCreationProjectTitleKeyboard();
            if (project.BeginManualProject(ChosenCreationProjectTitle)) Show(Page.RoomType);
        }

        void DrawManualProject()
        {
            CloseCreationProjectTitleKeyboard();
            if (!project.BeginManualProject(ChosenCreationProjectTitle)) return;
            creatingName = "Room";
            if (project.StartDraft(creatingName, RoomShape.Drawn)) OpenDraftPage();
        }

        void DrawProjectsHome()
        {
            var cards = new List<(string title, string detail, Action open, string id, RoomSaveStore store, string nameId, string projectId, bool deletable)>();
            foreach (var item in project.ScannedProjects())
            {
                var target = project.HomeStore.ForProject(item.Id);
                cards.Add((item.Title, "", () =>
                {
                    if (target.HasDraft) OpenDraft(target);
                    else if (project.OpenSaved(target)) { preview.SetView(RoomView.Plan); Show(Page.Editor); }
                }, "Open scanned room " + item.Id, target, "Project name " + item.Id, item.Id, true));
            }
            foreach (var item in project.ImportedHouses())
            {
                var target = project.HomeStore.ForProject(item.Id);
                cards.Add((item.Title, item.HasDraft ? "Resume imported house draft" : "Imported house",
                    () =>
                    {
                        if (item.HasDraft) OpenDraft(target);
                        else if (project.OpenSaved(target))
                        {
                            preview.SetView(RoomView.Plan);
                            Show(Page.Editor);
                        }
                    }, "Open imported house " + item.Id, target, "Project name " + item.Id, item.Id, true));
            }
            foreach (var item in project.ManualProjects())
            {
                var target = project.HomeStore.ForProject(item.Id);
                cards.Add((item.Title, item.HasDraft ? "Resume room draft" : "",
                    () =>
                    {
                        if (item.HasDraft) OpenDraft(target);
                        else if (project.OpenSaved(target)) Show(Page.Editor);
                    }, "Open manual project " + item.Id, target, "Project name " + item.Id, item.Id, true));
            }
            if (project.HomeStore.HasSave || project.HomeStore.HasDraft)
                cards.Add((HomeProjectCardTitle(), project.HomeStore.HasSave ? "" : "Resume room draft",
                    () =>
                    {
                        if (!project.HomeStore.HasSave) OpenDraft(project.HomeStore);
                        else if (project.OpenSaved()) Show(Page.Editor);
                    }, "Open saved room", project.HomeStore, "Project name home", null, true));
            var demoStore = project.HomeStore.ForProject("phase11-demo");
            cards.Add((demoStore.ReadProjectTitle("Six-room house demo"), "Two measured levels · 40 models", OpenDemoHouse,
                "Open demo house", demoStore, "Project name phase11-demo", "phase11-demo", false));

            Fill(layout, Paper, true);
            var header = Top(layout, "App header", 0, 130);
            var logo = Left(header, "OIS logo", 16, 17, 72, 48).gameObject.AddComponent<RawImage>();
            logo.texture = Resources.Load<Texture2D>("OisLogo");
            logo.raycastTarget = false;
            var title = Label(Span(header, "Page title", 20, 20), "Projects", 78, 44, 30, Ink, true);
            title.enableAutoSizing = true;
            title.fontSizeMin = 22;
            title.fontSizeMax = 30;
            title.textWrappingMode = TextWrappingModes.NoWrap;
            var start = Right(header, "New project", 64, 19, 132, 44);
            var startButton = Control(start, StartNamedProjectCreation, primary: true);
            ((Image)startButton.targetGraphic).sprite = floatingPill;
            start.Find("Fill").GetComponent<Image>().sprite = floatingPill;
            Icon(Left(start, "Add symbol", 12, 0, 18, 44), Kind.Add, OnSolid, 16);
            Label(Span(start, "New project label", 35, 9), "New project", 0, 44, 13, OnSolid, true);
            Tool(Right(header, "Settings", 14, 19, 44, 44), Kind.Settings, OpenSettings, bare: true);
            var viewport = Place(layout, "Page body", Vector2.zero, Vector2.one,
                Vector2.zero, new(0, -130));
            Fill(viewport, Paper, true);
            float height = 428 + (cards.Count - 1) * 92 + (project.HomeStore.HasDraft ? 64 : 0) + 60;
            scroll = PhoneLayout.Scroll(viewport, height);
            var body = scroll.content;
            var swipes = body.gameObject.AddComponent<ProjectSwipeGroup>();
            var featured = cards[0];
            var hero = Top(body, featured.id, 6, 394, 20);
            var heroImage = (Image)Control(hero, featured.open, bare: true).targetGraphic;
            heroImage.sprite = floatingPill;
            heroImage.type = Image.Type.Sliced;
            heroImage.color = Surface;
            hero.gameObject.AddComponent<Mask>().showMaskGraphic = true;

            bool featuredDetail = !string.IsNullOrEmpty(featured.detail);
            float captionHeight = featuredDetail ? 100 : 82;
            Cover(Place(hero, "Project preview", Vector2.zero, Vector2.one, new(0, captionHeight), Vector2.zero), featured.store, featured.projectId, true);
            var caption = Bottom(hero, "Project caption", 0, captionHeight);
            Fill(caption, MeasuredUiTheme.Caption);
            ProjectNameField(Top(Span(caption, "Featured project", 20, 83), featured.nameId,
                featuredDetail ? 8 : 19, 44), featured.store, featured.title, 22);
            if (featuredDetail)
                Label(Span(caption, "Featured project details", 20, 83), featured.detail, 52, 34, 12, Muted);
            var resume = Right(caption, "Continue project", 17, featuredDetail ? 26 : 17, 48, 48);
            Fill(resume, Solid, round: true).sprite = floatingPill;
            Icon(resume, Kind.Chevron, OnSolid, 18);

            float row = 420;
            for (int i = 1; i < cards.Count; ++i)
            {
                var card = cards[i];
                var area = ProjectSwipeCard(body, card.id, card.projectId, card.deletable, row, 84, swipes, out var rowSwipe);
                var open = Control(area, () => { if (!rowSwipe || !rowSwipe.SuppressClick) card.open(); }, bare: true);
                if (rowSwipe) open.targetGraphic.color = Paper;
                Cover(Left(area, "Project thumbnail", 0, 8, 70, 66), card.store, card.projectId);
                var copy = Span(area, "Project information", 85, 34);
                bool hasDetail = !string.IsNullOrEmpty(card.detail);
                ProjectNameField(Top(copy, card.nameId, hasDetail ? 4 : 20, 44), card.store, card.title, 16);
                if (hasDetail) Label(copy, card.detail, 42, 31, 12, Muted);
                Icon(Right(area, "Open", 1, 17, 22, 44), Kind.Chevron, Accent, 16);
                Fill(Bottom(area, "Project divider", 0, 1), Line);
                row += 92;
            }
            if (project.HomeStore.HasDraft)
            {
                ActionAt(body, "Resume draft", row + 6, () => OpenDraft(project.HomeStore), 0, .58f, primary: true, inset: 20);
                ActionAt(body, "Archive draft", row + 6, () =>
                {
                    if (project.ArchiveDraft(project.HomeStore)) Show(Page.Projects);
                }, .58f, 1, inset: 20);
                row += 64;
            }
            Status(body, row + 6, 54);
        }

        RectTransform ProjectSwipeCard(RectTransform body, string actionId, string stableId, bool deletable,
            float y, float height, ProjectSwipeGroup group, out ProjectCardSwipe swipe)
        {
            swipe = null;
            if (!deletable) return Top(body, actionId, y, height, 20);
            var slot = Top(body, "Project card " + (stableId ?? "home"), y, height, 20);
            slot.gameObject.AddComponent<RectMask2D>();
            var delete = Place(slot, "Delete project " + (stableId ?? "home"), Vector2.zero, Vector2.up,
                Vector2.zero, new(88, 0));
            ProjectCardSwipe contentSwipe = null;
            Control(delete, () =>
            {
                CloseProjectNameKeyboard(deactivateField: true);
                contentSwipe.Close();
                ConfirmProjectDeletion(stableId);
            }, primary: true);
            var red = Rgb(0x9d3739);
            delete.GetComponent<Image>().color = red;
            delete.Find("Fill").GetComponent<Image>().color = red;
            Label(delete, "Delete", 0, height, 14, OnSolid, true, center: true);
            var content = Place(slot, actionId, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            swipe = content.gameObject.AddComponent<ProjectCardSwipe>();
            swipe.Configure(content, slot, delete, scroll, group);
            contentSwipe = swipe;
            return content;
        }

        void Cover(RectTransform parent, RoomSaveStore store, string id, bool featured = false)
        {
            // The large preview shares one continuous rounded surface with its caption.
            if (!featured)
            {
                Fill(parent, Surface, round: true).sprite = floatingPill;
                parent.gameObject.AddComponent<Mask>();
            }
            var art = Place(parent, "Cover image", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            art.gameObject.AddComponent<ProjectCover>().Show(store, id == "phase11-demo");
        }

        void DrawBuildOptions(RectTransform body)
        {
            Tile("Room dimensions", 0, 0, Kind.Room, () => Show(Page.Dimensions));
            Tile("Doors / openings", 0, .5f, Kind.Door, () => OpenOpeningChoices(false));
            Tile("Add room", 86, 0, Kind.Add, () =>
            {
                if (project.HasDraft) project.Report("Resume the room draft from Projects.");
                else Show(Page.RoomType);
            });
            Tile("Move room", 86, .5f, Kind.Fit, StartMove);
            Tile("Windows", 172, 0, Kind.Layout, () => OpenOpeningChoices(true));
            Tile("Trim", 172, .5f, Kind.Roller, StartTrim);
            Tile("Edit wall placement", 258, 0, Kind.Layout, OpenWallEdit);

            Tile("Add partition", 258, .5f, Kind.Add, () => BeginPlacement(Ois.Rooms.FurnitureAsset.Partition));

            void Tile(string name, float y, float left, Kind symbol, Action action)
            {
                var tile = Top(body, name, y, 76, 12, left, left + .5f);
                Control(tile, action);
                Icon(Left(tile, "Tool icon", 15, 11, 24, 24), symbol, Accent, 22);
                Label(tile, name, 40, 28, 12, Ink, inset: 15);
            }
        }
    }
}
