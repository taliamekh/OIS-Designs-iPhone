using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Ois.RoomPreview
{
    internal sealed class FinishTargetOption
    {
        internal string StableId { get; }
        internal string Label { get; }
        internal bool Selected { get; }
        internal FinishTargetOption(string stableId, string label, bool selected)
        {
            if (string.IsNullOrWhiteSpace(stableId)) throw new ArgumentException("A stable room-side target ID is required.", nameof(stableId));
            StableId = stableId; Label = label ?? "Wall"; Selected = selected;
        }
    }
    internal sealed class FinishTargetSnapshot
    {
        internal string RoomTitle { get; }
        internal ReadOnlyCollection<FinishTargetOption> Targets { get; }
        internal bool WholeRoomSelected { get; }
        internal bool CanCommit { get; }
        internal FinishTargetSnapshot(string roomTitle, IEnumerable<FinishTargetOption> targets, bool wholeRoomSelected, bool canCommit)
        {
            RoomTitle = roomTitle ?? "Room";
            var copy = new List<FinishTargetOption>(); var ids = new HashSet<string>(StringComparer.Ordinal);
            if (targets != null) foreach (var option in targets)
            {
                if (option == null || !ids.Add(option.StableId)) throw new ArgumentException("Targets must have unique stable IDs.", nameof(targets));
                copy.Add(option);
            }
            Targets = copy.AsReadOnly(); WholeRoomSelected = wholeRoomSelected; CanCommit = canCommit;
        }
    }

    // Intent-only compact strip. A room's walls stay directly pickable in the
    // exposed stage; horizontally scrolling chips also reach hidden/shared faces.
    [DisallowMultipleComponent]
    internal sealed class FinishTargetPanel : MonoBehaviour
    {
        internal const float PreferredHeight = 92;
        RectTransform root, content;
        ScrollRect scroll;
        TMP_FontAsset font;
        Button whole, apply, done;
        int targetCount;
        Action<string> toggleTarget;

        internal static FinishTargetPanel Attach(RectTransform host, TMP_FontAsset font,
            Action<string> toggleTarget, Action selectWholeRoom, Action apply, Action done, Action cancel)
        {
            if (!host) return null;
            var panel = host.GetComponent<FinishTargetPanel>();
            if (!panel) panel = host.gameObject.AddComponent<FinishTargetPanel>();
            panel.Configure(host, font, toggleTarget, selectWholeRoom, apply, done, cancel); return panel;
        }
        void Configure(RectTransform host, TMP_FontAsset typeface, Action<string> toggle,
            Action selectWholeRoom, Action applyIntent, Action doneIntent, Action cancel)
        {
            MeasuredIntentUi.Remove(root); font = typeface; toggleTarget = toggle; targetCount = 0;
            root = MeasuredIntentUi.Child(host, "Finish targets"); MeasuredIntentUi.Stretch(root);
            // No root Image or scrim: this UI never consumes uncovered stage input.
            var all = MeasuredIntentUi.Child(root, "Finish whole room");
            MeasuredIntentUi.Row(all, 0, 44); all.anchorMax = Vector2.up; all.offsetMax = new(104, 0);
            whole = MeasuredIntentUi.Button(all, "Whole room", font, selectWholeRoom);
            var viewport = MeasuredIntentUi.Child(root, "Finish target viewport");
            MeasuredIntentUi.Row(viewport, 0, 44, 110);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = Color.clear;
            content = MeasuredIntentUi.Child(viewport, "Finish target choices");
            content.anchorMin = Vector2.zero; content.anchorMax = Vector2.up; content.pivot = Vector2.zero;
            content.offsetMin = content.offsetMax = Vector2.zero;
            scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport; scroll.content = content; scroll.horizontal = true; scroll.vertical = false;
            scroll.movementType = ScrollRect.MovementType.Clamped; scroll.scrollSensitivity = 32;
            apply = ActionButton("Finish Apply", "Apply", 0, applyIntent);
            done = ActionButton("Finish Done", "Done", 1, doneIntent);
            ActionButton("Finish Cancel", "Cancel", 2, cancel);
            SetSnapshot(new FinishTargetSnapshot("Room", null, false, false));
        }
        Button ActionButton(string id, string caption, int index, Action intent)
        {
            var rect = MeasuredIntentUi.Child(root, id);
            rect.anchorMin = new(index / 3f, 0); rect.anchorMax = new((index + 1) / 3f, 0);
            rect.offsetMin = new(index == 0 ? 0 : 3, 0); rect.offsetMax = new(index == 2 ? 0 : -3, 44);
            return MeasuredIntentUi.Button(rect, caption, font, intent, primary: index == 1);
        }
        internal void SetSnapshot(FinishTargetSnapshot snapshot)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (!root) return;
            float position = targetCount > 0 && float.IsFinite(scroll.horizontalNormalizedPosition)
                ? Mathf.Clamp01(scroll.horizontalNormalizedPosition) : 0;
            for (int i = content.childCount - 1; i >= 0; i--) MeasuredIntentUi.Remove((RectTransform)content.GetChild(i));
            float left = 0;
            foreach (var option in snapshot.Targets)
            {
                string caption = CompactLabel(snapshot.RoomTitle, option.Label);
                float width = Mathf.Clamp(caption.Length * 7 + 24, 72, 190);
                var rect = MeasuredIntentUi.Child(content, "Finish target " + option.StableId);
                rect.anchorMin = rect.anchorMax = Vector2.zero; rect.anchorMax = Vector2.up;
                rect.offsetMin = new(left, 0); rect.offsetMax = new(left + width, 0);
                var button = MeasuredIntentUi.Button(rect, caption, font, () => toggleTarget?.Invoke(option.StableId));
                SetChosen(button, option.Selected); left += width + 6;
            }
            content.sizeDelta = new(Mathf.Max(0, left - 6), 0);
            targetCount = snapshot.Targets.Count;
            whole.interactable = snapshot.Targets.Count > 0;
            SetChosen(whole, snapshot.WholeRoomSelected);
            apply.interactable = done.interactable = snapshot.CanCommit;
            scroll.horizontalNormalizedPosition = float.IsNaN(position) ? 0 : position;
        }
        static string CompactLabel(string room, string value)
        {
            string text = value.Replace(" (room side)", "");
            string prefix = room + " · ";
            return text.StartsWith(prefix, StringComparison.Ordinal) ? text.Substring(prefix.Length) : text;
        }
        static void SetChosen(Button button, bool selected)
        {
            MeasuredIntentUi.SetChosen(button, selected);
        }
    }
}
