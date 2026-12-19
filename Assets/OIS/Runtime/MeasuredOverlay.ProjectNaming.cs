using System;
using Ois.Rooms;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredOverlay
    {
        string newProjectTitleDraft = "", importedProjectTitleDraft;
        TMP_InputField projectNameField;
        FurnitureSearchKeyboard projectNameKeyboard;
        RectTransform projectNameKeyboardHost;
        ProjectCreationTitleKeyboardSizing projectNameKeyboardSizing;
        FurnitureSearchKeyboard creationProjectTitleKeyboard;

        string ChosenCreationProjectTitle => RoomSaveStore.NormalizeProjectTitle(newProjectTitleDraft) ?? "Untitled project";

        void StartNamedProjectCreation()
        {
            newProjectTitleDraft = "";
            Show(Page.NewProject);
        }

        void DrawCreationProjectTitle(RectTransform body)
        {
            Label(body, "Project name (optional)", 16, 22, 12, Muted, inset: 20, center: true);
            var input = Input(Top(body, "New project title", 42, 44, 20), newProjectTitleDraft, "Untitled project");
            input.textComponent.alignment = TextAlignmentOptions.Center;
            if (input.placeholder is TMP_Text hint) hint.alignment = TextAlignmentOptions.Center;
            input.characterLimit = ProjectTitleEditor.CharacterLimit;
            input.SetTextWithoutNotify(newProjectTitleDraft);
            input.contentType = TMP_InputField.ContentType.Standard;
            input.richText = false; input.textComponent.richText = false;
            input.keyboardType = TouchScreenKeyboardType.Default;
            input.shouldHideSoftKeyboard = false;
            input.shouldHideMobileInput = false;
            input.onValueChanged.AddListener(value => newProjectTitleDraft = value);
            var pageScroll = scroll;
            var host = Bottom(layout, "New project title keyboard", 0, FurnitureSearchKeyboard.PreferredHeight);
            PanelSurface(host);
            var visibility = host.gameObject.AddComponent<CanvasGroup>();
            visibility.alpha = 0; visibility.blocksRaycasts = false;
            var sizing = layout.gameObject.AddComponent<ProjectCreationTitleKeyboardSizing>();
            sizing.Configure(layout, host, pageScroll, input, visibility, HeaderHeight);
            creationProjectTitleKeyboard = FurnitureSearchKeyboard.Attach(input, host, font, sizing.SetVisible, "Done", null);
        }

        void CloseCreationProjectTitleKeyboard()
        {
            if (creationProjectTitleKeyboard) creationProjectTitleKeyboard.Close(true);
        }

        string HomeProjectCardTitle()
        {
            string fallback = "Measured room";
            try
            {
                fallback = (project.HomeStore.HasDraft ? project.HomeStore.LoadDraft()?.Draft.Name :
                    project.HomeStore.Load()?.Floor.Current.Rooms[0].Name) ?? fallback;
            }
            catch (Exception error) when (PlanImportSession.IsPlanError(error)) { }
            return project.HomeStore.ReadProjectTitle(fallback);
        }

        void ProjectNameField(RectTransform area, RoomSaveStore target, string title, float size)
        {
            // The name itself is the edit target. The surrounding card retains
            // its existing open action, while this input consumes name taps.
            var hit = Fill(area, Color.clear, raycast: true);
            var viewport = Span(area, "Project name viewport", 0, 0);
            viewport.gameObject.AddComponent<RectMask2D>();
            var text = Label(viewport, title, 0, 44, size, Ink, true);
            text.richText = false;
            text.enableAutoSizing = true;
            text.fontSizeMin = size >= 22 ? 18 : 14;
            text.fontSizeMax = size;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            area.gameObject.SetActive(false);
            var input = area.gameObject.AddComponent<ProjectNameInputField>();
            input.textViewport = viewport; input.textComponent = text; input.targetGraphic = hit;
            input.contentType = TMP_InputField.ContentType.Standard;
            input.lineType = TMP_InputField.LineType.SingleLine;
            input.keyboardType = TouchScreenKeyboardType.Default;
            input.characterLimit = ProjectTitleEditor.CharacterLimit;
            input.richText = false; input.text = title;
            input.shouldHideSoftKeyboard = false; input.shouldHideMobileInput = false;
            input.customCaretColor = true; input.caretColor = Ink; input.caretWidth = 2;
            input.transition = Selectable.Transition.None;
            string saved = title;
            bool finishing = false;
            input.onSelect.AddListener(_ => OpenProjectNameKeyboard(input));
            input.onEndEdit.AddListener(Finish);
            input.onSubmit.AddListener(Finish);
            area.gameObject.SetActive(true);

            void Finish(string value)
            {
                if (finishing) return;
                finishing = true;
                string clean = input.wasCanceled ? null : RoomSaveStore.NormalizeProjectTitle(value);
                if (clean != null && clean != saved && project.RenameProject(target, clean)) saved = clean;
                input.SetTextWithoutNotify(saved);
                if (projectNameField == input) CloseProjectNameKeyboard();
                input.DeactivateInputField();
                finishing = false;
            }
        }

        void OpenProjectNameKeyboard(TMP_InputField field)
        {
            if (projectNameField == field) return;
            CloseProjectNameKeyboard(deactivateField: true);
            projectNameField = field;
            if (TouchScreenKeyboard.isSupported) return;
            projectNameKeyboardHost = Bottom(layout, "Project name keyboard", 0, FurnitureSearchKeyboard.PreferredHeight);
            PanelSurface(projectNameKeyboardHost);
            var visibility = projectNameKeyboardHost.gameObject.AddComponent<CanvasGroup>();
            visibility.alpha = 0; visibility.blocksRaycasts = false;
            projectNameKeyboardSizing = projectNameKeyboardHost.gameObject.AddComponent<ProjectCreationTitleKeyboardSizing>();
            projectNameKeyboardSizing.Configure(layout, projectNameKeyboardHost, scroll, field, visibility, 82);
            projectNameKeyboard = FurnitureSearchKeyboard.Attach(field, projectNameKeyboardHost, font,
                projectNameKeyboardSizing.SetVisible, "Done", null);
            if (projectNameKeyboard) projectNameKeyboard.Open();
        }

        void CloseProjectNameKeyboard(bool deactivateField = false)
        {
            var field = projectNameField;
            projectNameField = null;
            if (projectNameKeyboard) projectNameKeyboard.Close();
            if (projectNameKeyboardSizing) projectNameKeyboardSizing.SetVisible(false);
            if (projectNameKeyboardHost) Destroy(projectNameKeyboardHost.gameObject);
            projectNameKeyboard = null; projectNameKeyboardHost = null; projectNameKeyboardSizing = null;
            if (deactivateField && field) field.DeactivateInputField();
        }
    }

    internal sealed class ProjectNameInputField : TMP_InputField, IInitializePotentialDragHandler
    {
        ProjectCardSwipe swipe;
        bool forwardingSwipe;

        public override void OnPointerDown(PointerEventData data)
        {
            swipe = GetComponentInParent<ProjectCardSwipe>();
            forwardingSwipe = swipe && !isFocused && data.button == PointerEventData.InputButton.Left;
            if (forwardingSwipe) swipe.OnPointerDown(data);
            else base.OnPointerDown(data);
        }
        public void OnInitializePotentialDrag(PointerEventData data)
        {
            if (forwardingSwipe && swipe) swipe.OnInitializePotentialDrag(data);
        }
        public override void OnBeginDrag(PointerEventData data)
        {
            if (forwardingSwipe && swipe) swipe.OnBeginDrag(data); else base.OnBeginDrag(data);
        }
        public override void OnDrag(PointerEventData data)
        {
            if (forwardingSwipe && swipe) swipe.OnDrag(data); else base.OnDrag(data);
        }
        public override void OnEndDrag(PointerEventData data)
        {
            if (forwardingSwipe && swipe) swipe.OnEndDrag(data); else base.OnEndDrag(data);
        }
        public override void OnPointerUp(PointerEventData data)
        {
            if (forwardingSwipe && swipe) swipe.OnPointerUp(data);
            base.OnPointerUp(data);
        }
        public override void OnPointerClick(PointerEventData data)
        {
            if (forwardingSwipe && swipe)
            {
                if (swipe.SuppressClick) return;
                base.OnPointerDown(data);
            }
            base.OnPointerClick(data);
        }

        public override void OnDeselect(BaseEventData data)
        {
            // The input module deselects before a key receives PointerDown.
            // A key on this field's keyboard continues the same edit.
            var keyboard = GetComponent<FurnitureSearchKeyboard>();
            if (keyboard && keyboard.ContainsPointer(data)) return;
            base.OnDeselect(data);
        }
    }

    internal sealed class ProjectCreationTitleKeyboardSizing : MonoBehaviour
    {
        RectTransform bounds, host, viewport;
        ScrollRect scroll;
        TMP_InputField field;
        CanvasGroup visibility;
        Vector2 originalBottom;
        float headerHeight;
        bool open;
        internal void Configure(RectTransform bounds, RectTransform host, ScrollRect scroll,
            TMP_InputField field, CanvasGroup visibility, float headerHeight)
        {
            this.bounds = bounds; this.host = host; this.scroll = scroll; this.field = field;
            this.visibility = visibility; this.headerHeight = headerHeight;
            viewport = (RectTransform)scroll.transform; originalBottom = viewport.offsetMin;
            Reflow();
        }
        internal void SetVisible(bool value)
        {
            open = value;
            if (visibility) { visibility.alpha = value ? 1 : 0; visibility.blocksRaycasts = value; }
            Reflow();
            if (value && field && scroll)
            {
                Canvas.ForceUpdateCanvases(); PhoneLayout.Reveal(scroll, field.GetComponent<RectTransform>());
            }
        }
        void OnRectTransformDimensionsChange() => Reflow();
        void Reflow()
        {
            if (!bounds || !host || !viewport) return;
            float height = Mathf.Min(FurnitureSearchKeyboard.PreferredHeight, Mathf.Max(44, bounds.rect.height - headerHeight - 80));
            host.offsetMin = Vector2.zero; host.offsetMax = new(0, height);
            viewport.offsetMin = originalBottom + Vector2.up * (open ? height : 0);
        }
    }

}
