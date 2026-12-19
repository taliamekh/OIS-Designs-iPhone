using System;
using TMPro;
using UnityEngine;

namespace Ois.RoomPreview
{
    // Only result work is coalesced. TMP's text/value events remain synchronous.
    [DisallowMultipleComponent]
    internal sealed class CatalogueSearchUpdates : MonoBehaviour
    {
        internal const float ResultIntervalSeconds = .05f;
        TMP_InputField field;
        Action<string> remember;
        Action apply;
        bool pending;
        int firstPendingFrame;
        double firstPendingTime, nextApplyTime;
        internal bool Pending => pending;
        internal int Requested { get; private set; }
        internal int Applied { get; private set; }
        internal int Coalesced { get; private set; }
        internal int Cancelled { get; private set; }
        internal int MaximumPendingFrames { get; private set; }
        internal double MaximumPendingMilliseconds { get; private set; }
        internal double LastApplyMilliseconds { get; private set; }
        internal double MaximumApplyMilliseconds { get; private set; }

        internal void Configure(TMP_InputField input, Action<string> rememberQuery, Action applyResults)
        {
            Cancel();
            field = input; remember = rememberQuery; apply = applyResults;
            nextApplyTime = 0;
            field.onValueChanged.AddListener(Changed);
            field.onSubmit.AddListener(Submitted);
        }

        void Changed(string value)
        {
            remember?.Invoke(value);
            Requested++;
            if (pending) Coalesced++;
            else
            {
                firstPendingFrame = Time.frameCount;
                firstPendingTime = Time.realtimeSinceStartupAsDouble;
            }
            pending = true;
        }

        void Submitted(string _) => Flush();
        void LateUpdate()
        {
            if (pending && Time.realtimeSinceStartupAsDouble >= nextApplyTime) Flush();
        }

        internal void Flush()
        {
            if (!pending || !field || !isActiveAndEnabled) return;
            pending = false;
            double now = Time.realtimeSinceStartupAsDouble;
            MaximumPendingFrames = Math.Max(MaximumPendingFrames, Time.frameCount - firstPendingFrame);
            MaximumPendingMilliseconds = Math.Max(MaximumPendingMilliseconds, (now - firstPendingTime) * 1000);
            // Measure from this apply, never the most recent key: a continuous
            // burst cannot indefinitely postpone its results.
            nextApplyTime = now + ResultIntervalSeconds;
            Applied++;
            apply?.Invoke();
            LastApplyMilliseconds = (Time.realtimeSinceStartupAsDouble - now) * 1000;
            MaximumApplyMilliseconds = Math.Max(MaximumApplyMilliseconds, LastApplyMilliseconds);
        }

        internal void Cancel()
        {
            if (pending) Cancelled++;
            pending = false;
            if (field)
            {
                field.onValueChanged.RemoveListener(Changed);
                field.onSubmit.RemoveListener(Submitted);
            }
            field = null; remember = null; apply = null;
        }

        void OnDisable() => Cancel();
        void OnDestroy() => Cancel();
    }
}
