using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using Newtonsoft.Json;
using Ois.Rooms;
using UnityEngine;

namespace Ois.RoomPreview
{
    // Metres in the imported model frame: glTFast reverses glTF X, Y remains up.
    // A revision is deliberately required; a new mesh cannot inherit an old guess.
    public sealed class LampEmitterDefinition
    {
        public string Revision { get; }
        public Vector3 LocalPosition { get; }
        public Vector3 LocalDirection { get; }
        public LightType Type { get; }
        public Color Colour { get; }
        public float TemperatureKelvin { get; }
        public float Range { get; }
        public float Intensity { get; }
        public float SpotAngle { get; }
        public float GlowRadius { get; }
        public IReadOnlyList<Vector3> GlowPositions { get; }
        public IReadOnlyList<Vector3> PracticalPositions { get; }
        public string GlowSurfaceMaterial { get; }
        public Color GlowEmission { get; }

        internal LampEmitterDefinition(FurnitureLampEmitters.Record record)
        {
            Revision = record.revision;
            LocalPosition = Vector(record.position);
            LocalDirection = Vector(record.direction).normalized;
            Type = record.lightType == "Spot" ? LightType.Spot : LightType.Point;
            Colour = new Color(record.colour[0], record.colour[1], record.colour[2]);
            TemperatureKelvin = record.temperatureKelvin;
            Range = Mathf.Clamp(record.range, .1f, FurnitureLampEmitters.MaximumRange);
            Intensity = Mathf.Clamp(record.intensity, 0, FurnitureLampEmitters.MaximumIntensity);
            SpotAngle = Mathf.Clamp(record.spotAngle, 15, 150);
            GlowRadius = Mathf.Clamp(record.glowRadius, .001f, .04f);
            var positions = new List<Vector3>();
            foreach (var position in record.glowPositions ?? new[] { record.position }) positions.Add(Vector(position));
            GlowPositions = new ReadOnlyCollection<Vector3>(positions);
            var practicals = new List<Vector3>();
            foreach (var position in record.practicalPositions ?? new[] { record.position }) practicals.Add(Vector(position));
            PracticalPositions = new ReadOnlyCollection<Vector3>(practicals);
            GlowSurfaceMaterial = record.glowSurfaceMaterial;
            var glowColour = record.glowColour == null ? Colour : new Color(record.glowColour[0], record.glowColour[1], record.glowColour[2]);
            GlowEmission = glowColour * Mathf.Clamp(record.glowEmission, 0, 2);
        }

        static Vector3 Vector(float[] value) => new(value[0], value[1], value[2]);
    }

    public static class FurnitureLampEmitters
    {
        // Intensity is the whole fixture's output, divided between its sources.
        // Core charges PracticalLightCount against its four-real-light budget;
        // placement previews never request a grant.
        public const float MaximumIntensity = .5f;
        public const float MaximumRange = 2.8f;
        static IReadOnlyDictionary<string, LampEmitterDefinition> definitions;
        public static int DefinitionCount => Definitions.Count;

        public static bool TryGet(FurnitureAsset asset, out LampEmitterDefinition definition)
        {
            definition = null;
            if (asset?.Entry == null) return false;
            return Definitions.TryGetValue(asset.Revision, out definition);
        }

        public static FurnitureLampEmitter Attach(FurnitureAsset asset, Transform placedRoot, bool isPreview)
        {
            if (!placedRoot) return null;
            var existing = placedRoot.GetComponent<FurnitureLampEmitter>();
            if (isPreview || !TryGet(asset, out var definition))
            {
                if (existing) existing.SetBudgetAllowed(false);
                return null;
            }
            if (!existing) existing = placedRoot.gameObject.AddComponent<FurnitureLampEmitter>();
            existing.Configure(definition);
            return existing;
        }

        static IReadOnlyDictionary<string, LampEmitterDefinition> Definitions
        {
            get
            {
                if (definitions != null) return definitions;
                var result = new Dictionary<string, LampEmitterDefinition>(StringComparer.Ordinal);
                var source = Resources.Load<TextAsset>("OisLampEmitters");
                if (source)
                {
                    try
                    {
                        var data = JsonConvert.DeserializeObject<Manifest>(source.text);
                        foreach (var record in data?.emitters ?? Array.Empty<Record>())
                        {
                            if (!record.Valid) continue;
                            result.Add(record.revision, new LampEmitterDefinition(record));
                        }
                    }
                    finally { Resources.UnloadAsset(source); }
                }
                return definitions = new ReadOnlyDictionary<string, LampEmitterDefinition>(result);
            }
        }

        [Serializable] internal sealed class Manifest { public Record[] emitters; }
        [Serializable] internal sealed class Record
        {
            public string revision, lightType, glowSurfaceMaterial;
            public float[] position, direction, colour;
            public float[] glowColour;
            public float[][] glowPositions, practicalPositions;
            public float temperatureKelvin, range, intensity, spotAngle, glowRadius, glowEmission;
            internal bool Valid => !string.IsNullOrWhiteSpace(revision) && revision.Contains("#") &&
                (lightType == "Point" || lightType == "Spot") && ValidVector(position) && ValidVector(direction) &&
                ValidVector(colour) && new Vector3(direction[0], direction[1], direction[2]).sqrMagnitude > .9f &&
                Finite(temperatureKelvin) && temperatureKelvin >= 1800 && temperatureKelvin <= 6500 &&
                Finite(range) && range > 0 && Finite(intensity) && intensity > 0 && Finite(spotAngle) &&
                Finite(glowRadius) && (glowPositions == null || Array.TrueForAll(glowPositions, ValidVector)) &&
                (practicalPositions == null || (practicalPositions.Length > 0 && practicalPositions.Length <= 4 &&
                    Array.TrueForAll(practicalPositions, ValidVector))) &&
                Finite(glowEmission) && (glowColour == null || ValidVector(glowColour));
            static bool ValidVector(float[] value) => value?.Length == 3 && Array.TrueForAll(value, Finite);
            static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
