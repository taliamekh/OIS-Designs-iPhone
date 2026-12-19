using System;
using System.Collections.Generic;
using System.Linq;
using Ois.Rooms;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Ois.RoomPreview
{
    public sealed partial class MeasuredGeometry
    {
        // Both current pipeline assets allow four additional lights per object.
        // A stricter per-level practical cap keeps imported lamps within that
        // mobile cost instead of increasing pipeline/shadow budgets.
        internal const int PracticalLightLimit = 4;
        string lightingFocusRoom;
        internal void SetLightFocus(string roomId) => lightingFocusRoom = roomId;

        // Default layer 0 retains the key and fill. Both URP profiles enable
        // light layers 1..7. Reserve them only for rooms with active lamps and
        // share the reservations with the other levels visible in House.
        List<(MeasuredGeometry owner, Bounds room, uint layer)> lightOwners = new();
        readonly Dictionary<string, uint> roomLights = new();
        readonly List<(Renderer renderer, string room, string other)> shellReceivers = new();
        readonly List<Renderer> furnitureReceivers = new();

        void TrackSurfaces(Transform root, int first, string room)
        {
            for (int i = first; i < root.childCount; i++)
                if (root.GetChild(i).TryGetComponent<Renderer>(out var receiver))
                    shellReceivers.Add((receiver, room, null));
        }

        void ReleaseLightLayers()
        {
            lightOwners.RemoveAll(entry => entry.owner == this);
            roomLights.Clear();
        }

        uint ReserveLightLayer(PlanRoom room)
        {
            if (roomLights.TryGetValue(room.Id, out uint mask)) return mask;
            // Distant rooms can share a layer when no practical could reach
            // the other shell. Account for the level alignment and elevation.
            var state = room.Interior;
            var bounds = new Bounds(transform.TransformPoint(World(room.Center, state.Height / 2)),
                new Vector3((float)state.Width, (float)state.Height, (float)state.Depth));
            bounds.Expand(2 * (float)RoomState.WallThickness);
            var reach = bounds;
            reach.Expand(2 * FurnitureLampEmitters.MaximumRange);
            uint unavailable = 0;
            foreach (var entry in lightOwners)
                if (entry.room.Intersects(reach)) unavailable |= entry.layer;
            for (uint layer = 2; layer <= 128; layer <<= 1)
            {
                if ((unavailable & layer) != 0) continue;
                lightOwners.Add((this, bounds, layer));
                return roomLights[room.Id] = layer;
            }
            // Never reuse another visible room's light through a solid floor.
            return 0;
        }

        internal void RefreshPracticalLightBudget()
        {
            bool hadLights = roomLights.Count != 0;
            ReleaseLightLayers();
            foreach (var instance in furniture.Values)
                if (instance.Root && instance.Root.GetComponent<FurnitureLampEmitter>() is { } emitter)
                    emitter.SetBudgetAllowed(false);
            if (renderedFloor == null || !isActiveAndEnabled) return;
            int granted = 0;
            foreach (var room in renderedFloor.Rooms.OrderBy(room => room.Id == lightingFocusRoom ? 0 : 1)
                .ThenBy(room => room.Id, StringComparer.Ordinal))
            foreach (var item in room.Furnishings.OrderBy(item => item.Id, StringComparer.Ordinal))
            {
                if (granted >= PracticalLightLimit) break;
                if (!furniture.TryGetValue(item.Id, out var instance) || !instance.Ready ||
                    !instance.Root || !instance.Root.gameObject.activeInHierarchy) continue;
                var emitter = instance.Root.GetComponent<FurnitureLampEmitter>();
                if (!emitter || !emitter.Practical) continue;
                int cost=emitter.PracticalLightCount;
                if (granted+cost>PracticalLightLimit) continue;
                uint layer = ReserveLightLayer(room);
                if (layer == 0) continue;
                foreach (var light in emitter.Practicals)
                    light.GetUniversalAdditionalLightData().renderingLayers = layer;
                emitter.SetBudgetAllowed(true);
                granted+=cost;
            }
            if (!hadLights && roomLights.Count == 0) return;
            foreach (var (receiver, room, other) in shellReceivers)
                receiver.renderingLayerMask = 1u | roomLights.GetValueOrDefault(room) |
                    (other == null ? 0u : roomLights.GetValueOrDefault(other));
            foreach (var room in renderedFloor.Rooms)
            foreach (var item in room.Furnishings)
            {
                if (!furniture.TryGetValue(item.Id, out var instance) || !instance.Root || !instance.Ready) continue;
                instance.Root.GetComponentsInChildren(true, furnitureReceivers);
                foreach (var receiver in furnitureReceivers)
                    receiver.renderingLayerMask = 1u | roomLights.GetValueOrDefault(room.Id);
            }
            furnitureReceivers.Clear();
        }
    }
}
